import { ApiError, importJobs, parseHtml, updateJob } from './api';
import { showBadge } from './feedback';
import { activeSettingsFromStore, loadSettings, loadStore, saveStore } from './settings';
import type {
  ExtensionRequest,
  ExtensionResponse,
  ImportResponse,
} from './types';

function isLinkedInJobsUrl(url: string | undefined): boolean {
  if (!url) return false;
  try {
    const parsed = new URL(url);
    return (
      parsed.hostname.endsWith('linkedin.com') &&
      parsed.pathname.includes('/jobs')
    );
  } catch {
    return false;
  }
}

async function getActiveTab(): Promise<chrome.tabs.Tab> {
  const [tab] = await chrome.tabs.query({ active: true, currentWindow: true });
  if (!tab?.id) throw new Error('No active tab.');
  return tab;
}

async function ensureContentScript(tabId: number): Promise<void> {
  try {
    const ping = (await chrome.tabs.sendMessage(tabId, {
      type: 'PING_CONTENT',
    })) as ExtensionResponse;
    if (ping.ok) return;
  } catch {
    // Not injected yet (common after Load unpacked / extension reload).
  }

  await chrome.scripting.executeScript({
    target: { tabId },
    files: ['content.js'],
  });
}

async function sendToTab<T = unknown>(
  tabId: number,
  message: ExtensionRequest,
): Promise<{ ok: true; message?: string; detail?: T } | { ok: false; error: string }> {
  await ensureContentScript(tabId);
  try {
    return (await chrome.tabs.sendMessage(tabId, message)) as ExtensionResponse & {
      detail?: T;
    };
  } catch (err) {
    const detail = err instanceof Error ? err.message : String(err);
    return {
      ok: false,
      error: `Could not reach the page script (${detail}). Refresh the tab and try again.`,
    };
  }
}

async function notifyPage(
  tabId: number | undefined,
  message: string,
  ok: boolean,
): Promise<void> {
  await showBadge(ok);
  if (!tabId) return;
  await sendToTab(tabId, { type: 'SHOW_TOAST', message, ok });
}

function formatImportMessage(result: ImportResponse): string {
  const totalTouched = result.added + result.updated;
  return `Imported ${totalTouched} jobs (${result.added} new) · batch ${result.importBatchId}`;
}

const END_OF_EXACT_MATCHES_TOAST = [
  'END OF EXACT MATCH JOBS',
  '',
  'LinkedIn is showing its “more results related to your search that may not be exact matches…” banner.',
  '',
  'That means you have reached the end of the exact-match job list for this search.',
  'Jobs below that banner were not imported. Later pages are related matches, not exact fits for the filters you used.',
  '',
  'Stop paging for more exact jobs. Treat this import as the last exact-match batch.',
].join('\n');

async function handleImportPageJobs(tab: chrome.tabs.Tab): Promise<ExtensionResponse> {
  if (!isLinkedInJobsUrl(tab.url)) {
    return { ok: false, error: 'Not a LinkedIn jobs page.' };
  }

  const settings = await loadSettings();
  const capture = await sendToTab<{ html: string; endOfExactMatches?: boolean }>(
    tab.id!,
    { type: 'IMPORT_PAGE_JOBS' },
  );
  if (!capture.ok) return capture;

  const html = capture.detail?.html ?? '';
  if (!html.trim()) {
    return { ok: false, error: 'Content script returned empty HTML.' };
  }

  const endOfExactMatches = !!capture.detail?.endOfExactMatches;

  const parsed = await parseHtml(settings, html);
  if (!parsed.jobs?.length) {
    if (endOfExactMatches) {
      return {
        ok: true,
        message: END_OF_EXACT_MATCHES_TOAST,
        detail: { endOfExactMatches: true, imported: false },
      };
    }
    return {
      ok: false,
      error: 'Parser found no jobs with a LinkedIn job id on this page.',
    };
  }

  const result = await importJobs(settings, parsed.jobs);
  const importLine = formatImportMessage(result);
  return {
    ok: true,
    message: endOfExactMatches
      ? `${importLine}\n\n${END_OF_EXACT_MATCHES_TOAST}`
      : importLine,
    detail: { ...result, endOfExactMatches },
  };
}

async function handleSaveOpenDescription(tab: chrome.tabs.Tab): Promise<ExtensionResponse> {
  if (!isLinkedInJobsUrl(tab.url)) {
    return { ok: false, error: 'Not a LinkedIn jobs page.' };
  }

  const settings = await loadSettings();
  const capture = await sendToTab<{
    linkedInJobId: string;
    jobDescription: string;
    jobTitle: string | null;
    company: string | null;
    location: string | null;
    compensationText: string | null;
    postedDateText: string | null;
    applyCount: number | null;
    remote: boolean | null;
    rawPasteJd: string | null;
  }>(tab.id!, { type: 'SAVE_OPEN_DESCRIPTION' });
  if (!capture.ok) return capture;

  const detail = capture.detail;
  if (!detail?.linkedInJobId || !detail.jobDescription) {
    return { ok: false, error: 'Missing job id or description from the page.' };
  }

  const patch: {
    jobDescription: string;
    rawPasteJd: string;
    jobTitle?: string;
    company?: string;
    location?: string;
    compensationText?: string;
    postedDateText?: string;
    applyCount?: number;
    remote?: boolean;
  } = {
    jobDescription: detail.jobDescription,
    rawPasteJd: detail.rawPasteJd?.trim() || 'RawPasteJD',
  };
  if (detail.jobTitle?.trim()) patch.jobTitle = detail.jobTitle.trim();
  if (detail.company?.trim()) patch.company = detail.company.trim();
  if (detail.location?.trim()) patch.location = detail.location.trim();
  if (detail.compensationText?.trim()) {
    patch.compensationText = detail.compensationText.trim();
  }
  if (detail.postedDateText) patch.postedDateText = detail.postedDateText;
  if (detail.applyCount != null && Number.isFinite(detail.applyCount)) {
    patch.applyCount = detail.applyCount;
  }
  if (detail.remote != null) patch.remote = detail.remote;

  try {
    let created = false;
    let updated;
    try {
      updated = await updateJob(settings, detail.linkedInJobId, patch);
    } catch (err) {
      if (!(err instanceof ApiError) || err.status !== 404) throw err;

      // Related/non-imported jobs (e.g. past the exact-match banner) can still be saved
      // by creating the row first from the open details panel.
      const title = detail.jobTitle?.trim() || 'Untitled job';
      const company = detail.company?.trim() || 'Unknown company';
      const imported = await importJobs(settings, [
        {
          linkedInJobId: detail.linkedInJobId,
          jobTitle: title,
          company,
          location: detail.location?.trim() || null,
          compensationText: detail.compensationText?.trim() || null,
          viewed: true,
          isTopApplicant: false,
          applied: false,
          ignored: false,
          remote: detail.remote ?? false,
          applyCount:
            detail.applyCount != null && Number.isFinite(detail.applyCount)
              ? detail.applyCount
              : 0,
          postedDateText: detail.postedDateText,
          jobDescription: detail.jobDescription,
          rawPasteJd: detail.rawPasteJd?.trim() || 'RawPasteJD',
          applyUrl: `https://www.linkedin.com/jobs/view/${detail.linkedInJobId}/`,
        },
      ]);
      if (imported.errors?.length && imported.added + imported.updated === 0) {
        const first = imported.errors[0];
        return {
          ok: false,
          error: first?.error
            ? `Could not add job to JobGrid: ${first.error}`
            : 'Could not add job to JobGrid.',
        };
      }

      updated = await updateJob(settings, detail.linkedInJobId, patch);
      created = true;
    }

    const company = updated.company ?? detail.company ?? 'Unknown';
    const title = updated.jobTitle ?? detail.jobTitle ?? detail.linkedInJobId;
    const apps =
      updated.applyCount != null
        ? updated.applyCount
        : (detail.applyCount ?? null);
    const appsNote = apps != null ? ` · Apps ${apps}` : '';
    const createdNote = created ? ' (added to JobGrid)' : '';
    return {
      ok: true,
      message: `Saved description${createdNote} — ${company} / ${title}${appsNote}`,
      detail: updated,
    };
  } catch (err) {
    return {
      ok: false,
      error: err instanceof Error ? err.message : String(err),
    };
  }
}

async function runCommand(
  handler: (tab: chrome.tabs.Tab) => Promise<ExtensionResponse>,
): Promise<void> {
  let tabId: number | undefined;
  try {
    const tab = await getActiveTab();
    tabId = tab.id;
    const result = await handler(tab);
    if (result.ok) {
      await notifyPage(tabId, result.message ?? 'OK', true);
    } else {
      await notifyPage(tabId, result.error, false);
    }
  } catch (err) {
    const message = err instanceof Error ? err.message : String(err);
    await notifyPage(tabId, message, false);
  }
}

chrome.commands.onCommand.addListener((command) => {
  if (command === 'import-jobs') {
    void runCommand(handleImportPageJobs);
    return;
  }
  if (command === 'save-description') {
    void runCommand(handleSaveOpenDescription);
  }
});

chrome.runtime.onMessage.addListener(
  (message: ExtensionRequest, _sender, sendResponse: (response: ExtensionResponse) => void) => {
    void (async () => {
      try {
        switch (message.type) {
          case 'GET_SETTINGS': {
            const store = await loadStore();
            sendResponse({
              ok: true,
              store,
              settings: activeSettingsFromStore(store),
            });
            return;
          }
          case 'SAVE_SETTINGS': {
            const store = await saveStore(message.store);
            sendResponse({
              ok: true,
              store,
              settings: activeSettingsFromStore(store),
            });
            return;
          }
          case 'IMPORT_PAGE_JOBS': {
            const tab = await getActiveTab();
            const result = await handleImportPageJobs(tab);
            if (result.ok) await notifyPage(tab.id, result.message ?? 'OK', true);
            else await notifyPage(tab.id, result.error, false);
            sendResponse(result);
            return;
          }
          case 'SAVE_OPEN_DESCRIPTION': {
            const tab = await getActiveTab();
            const result = await handleSaveOpenDescription(tab);
            if (result.ok) await notifyPage(tab.id, result.message ?? 'OK', true);
            else await notifyPage(tab.id, result.error, false);
            sendResponse(result);
            return;
          }
          case 'PING_CONTENT': {
            const tab = await getActiveTab();
            if (!tab.id) {
              sendResponse({ ok: false, error: 'No active tab.' });
              return;
            }
            sendResponse(await sendToTab(tab.id, { type: 'PING_CONTENT' }));
            return;
          }
          default:
            sendResponse({ ok: false, error: 'Unknown message type.' });
        }
      } catch (err) {
        sendResponse({
          ok: false,
          error: err instanceof Error ? err.message : String(err),
        });
      }
    })();
    return true;
  },
);
