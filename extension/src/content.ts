import type { ExtensionRequest, ExtensionResponse } from './types';

const TOAST_MS = 3000;
const MIN_DESCRIPTION_CHARS = 200;

function isLinkedInJobsPage(): boolean {
  try {
    return (
      location.hostname.endsWith('linkedin.com') && location.pathname.includes('/jobs')
    );
  } catch {
    return false;
  }
}

function extractLinkedInJobIdFromUrl(url: string): string | null {
  const patterns = [/currentJobId=(\d+)/i, /\/jobs\/view\/(\d+)/i];
  for (const pattern of patterns) {
    const match = url.match(pattern);
    if (match?.[1]) return match[1];
  }
  return null;
}

function normalizeText(value: string | null | undefined): string | null {
  if (!value) return null;
  const cleaned = value
    .replace(/\u00a0/g, ' ')
    .replace(/[ \t]+\n/g, '\n')
    .replace(/\n{3,}/g, '\n\n')
    .replace(/[ \t]{2,}/g, ' ')
    .trim();
  return cleaned.length > 0 ? cleaned : null;
}

function stripShowMoreLess(text: string): string {
  return text
    .replace(/\bshow more\b/gi, '')
    .replace(/\bshow less\b/gi, '')
    .replace(/\bsee more\b/gi, '')
    .replace(/\bsee less\b/gi, '')
    .replace(/\n{3,}/g, '\n\n')
    .trim();
}

function capturePageHtml(): string {
  return document.documentElement.outerHTML;
}

function queryFirst(root: ParentNode, selectors: string[]): Element | null {
  for (const selector of selectors) {
    const node = root.querySelector(selector);
    if (node) return node;
  }
  return null;
}

function findDetailsRoot(): Element {
  return (
    queryFirst(document, [
      '.jobs-search__job-details--container',
      '.jobs-search__job-details',
      '.jobs-details',
      '.job-view-layout',
      'div.scaffold-layout__detail',
      'section.scaffold-layout__detail',
      'main',
    ]) ?? document.body
  );
}

/** Prefer paragraph/list structure so line breaks survive. */
function textWithBreaks(node: Element): string {
  const clone = node.cloneNode(true) as HTMLElement;

  // Do NOT strip [aria-hidden="true"] — LinkedIn often puts the visible job text there.
  for (const el of Array.from(clone.querySelectorAll('script, style'))) {
    el.remove();
  }
  for (const el of Array.from(clone.querySelectorAll('button'))) {
    el.remove();
  }

  for (const br of Array.from(clone.querySelectorAll('br'))) {
    br.replaceWith(document.createTextNode('\n'));
  }
  for (const block of Array.from(
    clone.querySelectorAll('p, li, h1, h2, h3, h4, h5, h6, tr, section, article'),
  )) {
    block.append(document.createTextNode('\n'));
  }
  for (const li of Array.from(clone.querySelectorAll('li'))) {
    if (!(li.textContent || '').trim().startsWith('•')) {
      li.prepend(document.createTextNode('• '));
    }
  }

  let text = stripShowMoreLess(normalizeText(clone.innerText || clone.textContent) ?? '');
  text = text.replace(/^about the job\s*/i, '').replace(/^about the role\s*/i, '').trim();
  return text;
}

function aboutTheJobHeadings(root: ParentNode): Element[] {
  const headings: Element[] = [];
  for (const el of Array.from(root.querySelectorAll('h2, h3, span, div, p, strong'))) {
    const label = (el.textContent || '').replace(/\s+/g, ' ').trim().toLowerCase();
    if (label === 'about the job' || label === 'about the role') {
      headings.push(el);
    }
  }
  return headings;
}

function descriptionCandidates(root: ParentNode): Element[] {
  const found: Element[] = [];
  const seen = new Set<Element>();

  const add = (node: Element | null | undefined) => {
    if (!node || seen.has(node)) return;
    seen.add(node);
    found.push(node);
  };

  for (const heading of aboutTheJobHeadings(root)) {
    const section = heading.closest('section, article, div');
    add(
      section?.querySelector(
        '#job-details, .jobs-description__content, .jobs-box__html-content, .jobs-description-content__text, .jobs-description',
      ),
    );
    // Sibling / following content after the heading often holds the body.
    let sibling = heading.nextElementSibling;
    for (let i = 0; i < 4 && sibling; i++) {
      add(sibling);
      sibling = sibling.nextElementSibling;
    }
    if (section) add(section);
    if (heading.parentElement) add(heading.parentElement);
  }

  for (const selector of [
    '#job-details',
    '.jobs-description__content',
    '.jobs-box__html-content',
    '.jobs-description-content__text',
    '.jobs-description__container',
    '.jobs-description',
    'article.jobs-description__container',
    '[class*="jobs-description"]',
  ]) {
    for (const node of Array.from(root.querySelectorAll(selector))) {
      add(node);
    }
  }

  return found;
}

function bestDescriptionText(root: ParentNode): { text: string | null; length: number } {
  let best = '';
  for (const candidate of descriptionCandidates(root)) {
    const text = textWithBreaks(candidate);
    if (text.length > best.length) best = text;
  }

  // Last resort: largest readable block inside the details pane.
  if (best.length < MIN_DESCRIPTION_CHARS) {
    for (const node of Array.from(root.querySelectorAll('article, section, div'))) {
      const className = typeof node.className === 'string' ? node.className.toLowerCase() : '';
      if (
        className &&
        !className.includes('description') &&
        !className.includes('job-detail') &&
        !className.includes('jobs-box')
      ) {
        continue;
      }
      const text = textWithBreaks(node);
      if (text.length > best.length) best = text;
    }
  }

  return { text: best || null, length: best.length };
}

function findTopCard(root: Element): Element {
  return (
    queryFirst(root, [
      '.job-details-jobs-unified-top-card',
      '.jobs-unified-top-card',
      '.jobs-details-top-card',
      '.job-view-layout .jobs-details__main-content',
    ]) ?? root
  );
}

function elementText(el: Element | null | undefined): string {
  if (!el) return '';
  const raw = el instanceof HTMLElement ? el.innerText : el.textContent;
  return normalizeText(raw) ?? '';
}

/** Prefer click-stats labels; allow exact "N applicants" only on leaf nodes. */
const CLICKED_APPLY_EXACT_RE =
  /^(?:over\s+)?(\d+)\s+(?:person|people)\s+clicked\s+apply$/i;
const CLICKED_APPLY_LOOSE_RE =
  /\b(?:over\s+)?(\d+)\s+(?:person|people)\s+clicked\s+apply\b/i;
const APPLICANTS_EXACT_RE = /^(?:over\s+)?(\d+)\s+applicants?$/i;

function parseClickedApplyCount(text: string): number | null {
  const match = text.match(CLICKED_APPLY_EXACT_RE) ?? text.match(CLICKED_APPLY_LOOSE_RE);
  if (!match?.[1]) return null;
  const n = Number.parseInt(match[1], 10);
  return Number.isFinite(n) ? n : null;
}

function parseApplicantsExact(text: string): number | null {
  const match = text.match(APPLICANTS_EXACT_RE);
  if (!match?.[1]) return null;
  const n = Number.parseInt(match[1], 10);
  return Number.isFinite(n) ? n : null;
}

/**
 * LinkedIn's newer UI uses hashed class names, so CSS top-card selectors often
 * miss. Find the leaf label that literally says "N person(s) clicked apply"
 * (or exact "N applicants").
 */
function extractApplyCount(scope: ParentNode): number | null {
  let applicantsFallback: number | null = null;
  const nodes = scope.querySelectorAll('span, p, li');
  for (const el of Array.from(nodes)) {
    if (el.children.length > 0) continue;
    const label = normalizeText(el.textContent);
    if (!label || label.length > 60) continue;

    const clicked = parseClickedApplyCount(label);
    if (clicked != null) return clicked;

    if (applicantsFallback == null) {
      applicantsFallback = parseApplicantsExact(label);
    }
  }

  const fromText = parseClickedApplyCount(elementText(scope as Element));
  if (fromText != null) return fromText;
  return applicantsFallback;
}

/** Posted / clicks / remote from the open job details header. */
function extractOpenJobMeta(root: Element): {
  postedDateText: string | null;
  applyCount: number | null;
  remote: boolean | null;
} {
  const topCard = findTopCard(root);
  const tertiary = queryFirst(topCard, [
    '.job-details-jobs-unified-top-card__tertiary-description-container',
    '.jobs-unified-top-card__tertiary-description-container',
    '.jobs-unified-top-card__tertiary-description',
    '[class*="tertiary-description"]',
  ]);
  const primary = queryFirst(topCard, [
    '.job-details-jobs-unified-top-card__primary-description-container',
    '.jobs-unified-top-card__primary-description',
    '[class*="primary-description"]',
  ]);

  // Prefer compact header slices; fall back to top-card / details preface.
  const headerBits = [
    elementText(tertiary),
    elementText(primary),
    elementText(topCard).slice(0, 1200),
    elementText(root).slice(0, 1500),
  ].filter((s) => s.length > 0);
  const text = headerBits.join('\n');

  const postedMatch = text.match(
    /\b((?:reposted\s+)?(?:\d+\s+(?:minute|minutes|hour|hours|day|days|week|weeks|month|months|year|years)\s+ago)|(?:just now)|(?:today)|(?:yesterday))\b/i,
  );
  const postedDateText = postedMatch?.[1]?.trim() ?? null;

  // Prefer details panel; only then document (still "clicked apply" only).
  const applyCount =
    extractApplyCount(root) ??
    (root !== document.body ? extractApplyCount(document.body) : null);

  let remote: boolean | null = null;
  const insightNodes = topCard.querySelectorAll(
    [
      '.job-details-jobs-unified-top-card__job-insight',
      '.jobs-unified-top-card__job-insight',
      'li',
      'button',
      'span',
    ].join(','),
  );
  for (const el of Array.from(insightNodes)) {
    const label = normalizeText(el.textContent);
    if (!label || label.length > 40) continue;
    if (/^remote$/i.test(label)) {
      remote = true;
      break;
    }
    if (/^(on-?site|hybrid)$/i.test(label)) {
      remote = false;
    }
  }
  if (remote === null && /\bremote\b/i.test(text) && !/\b(on-?site|hybrid)\b/i.test(text)) {
    // Location line sometimes is just "Remote"
    const locLine = text.split('\n').find((line) => /^remote$/i.test(line.trim()));
    if (locLine) remote = true;
  }

  return {
    postedDateText,
    applyCount,
    remote,
  };
}

function captureOpenJobDescription(): {
  linkedInJobId: string | null;
  jobDescription: string | null;
  jobTitle: string | null;
  company: string | null;
  postedDateText: string | null;
  applyCount: number | null;
  remote: boolean | null;
  error?: string;
} {
  const empty = {
    linkedInJobId: null as string | null,
    jobDescription: null as string | null,
    jobTitle: null as string | null,
    company: null as string | null,
    postedDateText: null as string | null,
    applyCount: null as number | null,
    remote: null as boolean | null,
  };

  if (!isLinkedInJobsPage()) {
    return { ...empty, error: 'Not a LinkedIn jobs page.' };
  }

  const linkedInJobId = extractLinkedInJobIdFromUrl(location.href);
  if (!linkedInJobId) {
    return {
      ...empty,
      error:
        'Could not find a LinkedIn job id in the URL (currentJobId or /jobs/view/{id}).',
    };
  }

  const root = findDetailsRoot();
  const { text: jobDescription, length } = bestDescriptionText(root);
  if (!jobDescription || length < MIN_DESCRIPTION_CHARS) {
    return {
      ...empty,
      linkedInJobId,
      error: `Job description not loaded yet (${length} chars, need ${MIN_DESCRIPTION_CHARS}). Open a job card, wait for the details panel, expand “See more” if shown, then try again.`,
    };
  }

  const title =
    normalizeText(
      queryFirst(root, [
        '.job-details-jobs-unified-top-card__job-title',
        '.jobs-unified-top-card__job-title',
        'h1.t-24',
        'h1',
      ])?.textContent,
    ) ?? null;

  const company =
    normalizeText(
      queryFirst(root, [
        '.job-details-jobs-unified-top-card__company-name',
        '.jobs-unified-top-card__company-name',
        'a[href*="/company/"]',
      ])?.textContent,
    ) ?? null;

  const meta = extractOpenJobMeta(root);

  return {
    linkedInJobId,
    jobDescription,
    jobTitle: title,
    company,
    postedDateText: meta.postedDateText,
    applyCount: meta.applyCount,
    remote: meta.remote,
  };
}

function showToast(message: string, ok: boolean): void {
  const existing = document.getElementById('jobgrid-toast');
  if (existing) existing.remove();

  const toast = document.createElement('div');
  toast.id = 'jobgrid-toast';
  toast.textContent = message;
  toast.setAttribute('role', 'status');
  Object.assign(toast.style, {
    position: 'fixed',
    right: '16px',
    bottom: '16px',
    zIndex: '2147483647',
    maxWidth: '360px',
    padding: '10px 14px',
    borderRadius: '10px',
    font: '600 13px/1.35 Segoe UI, system-ui, sans-serif',
    color: '#fff',
    background: ok ? '#065f46' : '#b91c1c',
    boxShadow: '0 8px 24px rgba(0,0,0,0.28)',
    whiteSpace: 'pre-wrap',
    pointerEvents: 'none',
  });
  document.documentElement.appendChild(toast);
  window.setTimeout(() => toast.remove(), TOAST_MS);
}

function matchesShortcut(
  event: KeyboardEvent,
  key: string,
): 'altShift' | 'ctrlShift' | null {
  const isKey = event.key.toLowerCase() === key.toLowerCase();
  if (!isKey || event.repeat) return null;
  if (event.altKey && event.shiftKey && !event.ctrlKey && !event.metaKey) return 'altShift';
  if (event.ctrlKey && event.shiftKey && !event.altKey && !event.metaKey) return 'ctrlShift';
  return null;
}

/** In-page fallback when chrome.commands are unset (common after Reload) or Alt+Shift is stolen by Windows. */
function installPageShortcuts(): void {
  window.addEventListener(
    'keydown',
    (event) => {
      const importMatch = matchesShortcut(event, 'a');
      const saveMatch = matchesShortcut(event, 's');
      if (!importMatch && !saveMatch) return;

      event.preventDefault();
      event.stopPropagation();

      const type = importMatch ? 'IMPORT_PAGE_JOBS' : 'SAVE_OPEN_DESCRIPTION';
      // Background shows toast + badge; only surface a local error if messaging fails entirely.
      void chrome.runtime.sendMessage({ type }).catch((err: unknown) => {
        showToast(err instanceof Error ? err.message : String(err), false);
      });
    },
    true,
  );
}

installPageShortcuts();

chrome.runtime.onMessage.addListener(
  (message: ExtensionRequest, _sender, sendResponse: (response: ExtensionResponse) => void) => {
    void (async () => {
      try {
        if (message.type === 'SHOW_TOAST') {
          showToast(message.message, message.ok);
          sendResponse({ ok: true, message: 'Toast shown.' });
          return;
        }

        if (message.type === 'PING_CONTENT') {
          sendResponse({ ok: true, message: 'LinkedIn content script ready.' });
          return;
        }

        if (message.type === 'IMPORT_PAGE_JOBS') {
          if (!isLinkedInJobsPage()) {
            sendResponse({ ok: false, error: 'Not a LinkedIn jobs page.' });
            return;
          }
          const html = capturePageHtml();
          sendResponse({
            ok: true,
            message: 'Captured page HTML.',
            detail: { html },
          });
          return;
        }

        if (message.type === 'SAVE_OPEN_DESCRIPTION') {
          const captured = captureOpenJobDescription();
          if (captured.error || !captured.linkedInJobId || !captured.jobDescription) {
            sendResponse({
              ok: false,
              error: captured.error ?? 'Could not capture job description.',
            });
            return;
          }
          sendResponse({
            ok: true,
            message: 'Captured open job description.',
            detail: captured,
          });
          return;
        }

        sendResponse({ ok: false, error: `Unsupported message: ${message.type}` });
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
