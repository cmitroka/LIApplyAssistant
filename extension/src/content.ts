import type { ExtensionRequest, ExtensionResponse } from './types';

const TOAST_MS = 3000;
const TOAST_MS_LONG = 14000;
const MIN_DESCRIPTION_CHARS = 200;

/** LinkedIn injects this when the exact-match list is exhausted and related jobs begin. */
const END_OF_EXACT_MATCHES_RE =
  /We found more results related to your search that may not be exact matches,?\s*but could still be a great fit\.?/i;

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

/**
 * First text node of the exact-match banner, ignoring script/style payloads.
 * The match can be split across nodes ("…exact matches," / "but could still…").
 */
function findEndOfExactMatchesTextNode(root: Node): Text | null {
  const doc = root.ownerDocument ?? document;
  const walker = doc.createTreeWalker(root, NodeFilter.SHOW_TEXT, {
    acceptNode(node) {
      const parent = node.parentElement;
      if (!parent || parent.closest('script, style, noscript, template')) {
        return NodeFilter.FILTER_REJECT;
      }
      return NodeFilter.FILTER_ACCEPT;
    },
  });

  let combined = '';
  const nodes: { node: Text; start: number }[] = [];
  let current = walker.nextNode();
  while (current) {
    const text = (current.textContent ?? '').replace(/\s+/g, ' ');
    nodes.push({ node: current as Text, start: combined.length });
    combined += text;
    if (combined.length > 40 && END_OF_EXACT_MATCHES_RE.test(combined)) break;
    current = walker.nextNode();
  }

  const match = END_OF_EXACT_MATCHES_RE.exec(combined);
  if (!match) return null;

  let cut: Text | null = null;
  for (const entry of nodes) {
    if (entry.start <= match.index) cut = entry.node;
    else break;
  }
  return cut;
}

/** Drop the banner node and every node that follows it in document order. */
function removeNodeAndFollowing(start: Node): void {
  let current: Node | null = start;
  let removeCurrent = true;
  while (current) {
    const parent: ParentNode | null = current.parentNode;
    if (!parent) break;
    let sibling = current.nextSibling;
    while (sibling) {
      const next = sibling.nextSibling;
      parent.removeChild(sibling);
      sibling = next;
    }
    if (removeCurrent) parent.removeChild(current);
    removeCurrent = false;
    if (parent instanceof Element && (parent.tagName === 'BODY' || parent.tagName === 'HTML')) {
      break;
    }
    current = parent;
  }
}

/**
 * Page HTML for import. When LinkedIn inserts the related-results banner,
 * the banner and everything after it (related cards, later markup) is omitted.
 */
function capturePageHtml(): { html: string; endOfExactMatches: boolean } {
  const clone = document.documentElement.cloneNode(true) as HTMLElement;
  const banner = findEndOfExactMatchesTextNode(clone);
  if (banner) {
    removeNodeAndFollowing(banner);
  }

  let html = clone.outerHTML;
  let endOfExactMatches = banner != null;
  if (!endOfExactMatches) {
    const inline = END_OF_EXACT_MATCHES_RE.exec(html);
    if (inline && inline.index >= 0) {
      html = html.slice(0, inline.index);
      endOfExactMatches = true;
    }
  }

  return { html, endOfExactMatches };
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
  const known =
    queryFirst(root, [
      '.job-details-jobs-unified-top-card',
      '.jobs-unified-top-card',
      '.jobs-details-top-card',
      '.top-card-layout',
      '.job-view-layout .jobs-details__main-content',
    ]);
  if (known) return known;

  // Hashed LinkedIn classes: climb from an apply-count leaf to a compact header.
  for (const el of Array.from(root.querySelectorAll('span, p'))) {
    if (el.children.length > 0) continue;
    const label = normalizeText(el.textContent);
    if (!label || !APPLY_COUNT_RE.test(label)) continue;
    let node: Element = el;
    for (let i = 0; i < 6; i++) {
      const parent: Element | null = node.parentElement;
      if (!parent || parent === root) break;
      node = parent;
    }
    return node;
  }

  return root;
}

function elementText(el: Element | null | undefined): string {
  if (!el) return '';
  const raw = el instanceof HTMLElement ? el.innerText : el.textContent;
  return normalizeText(raw) ?? '';
}

/**
 * Header apply signals only:
 * - "N person/people clicked apply"
 * - "N applicants" / "Over N applicants"
 * "Over N" always stores N+1 (LinkedIn's lower bound).
 */
const APPLY_COUNT_RE =
  /^(?:(over)\s+)?(\d+)\s+(?:(?:person|people)\s+clicked\s+apply|applicants?)$/i;

function parseClickedApplyCount(text: string): number | null {
  const match = text.trim().match(APPLY_COUNT_RE);
  if (!match?.[2]) return null;
  const n = Number.parseInt(match[2], 10);
  if (!Number.isFinite(n)) return null;
  return match[1] ? n + 1 : n;
}

/**
 * Apply clicks for the *open* job only. Stay inside the details header —
 * never scan the left rail / document (that caused wrong Apps values).
 */
function extractApplyCountFromHeader(
  topCard: Element,
  tertiary: Element | null,
  primary: Element | null,
): number | null {
  const scopes = [tertiary, primary, topCard].filter(
    (el): el is Element => el != null,
  );

  for (const scope of scopes) {
    for (const el of Array.from(scope.querySelectorAll('span, p'))) {
      if (el.children.length > 0) continue;
      const label = normalizeText(el.textContent);
      if (!label || label.length > 80) continue;
      const n = parseClickedApplyCount(label);
      if (n != null) return n;
    }

    // "City · 4 hours ago · 1 person clicked apply"
    for (const part of elementText(scope).split(/[·•|\n]+/)) {
      const n = parseClickedApplyCount(part);
      if (n != null) return n;
    }
  }

  return null;
}

function looksLikeCompensation(label: string): boolean {
  return (
    /\$\s*\d/.test(label) ||
    /\d{2,3}\s*[kK]\s*(?:\/?\s*yr|\/?\s*year|[-–—to])/i.test(label) ||
    /\d{2,3}\s*[kK]\b/.test(label)
  );
}

/** When DOM title selectors miss, title is usually the line after company in the top card. */
function extractTitleFromHeaderText(
  headerText: string,
  company: string | null,
): string | null {
  const lines = headerText
    .split('\n')
    .map((l) => l.trim())
    .filter((l) => l.length > 0);
  let start = 0;
  if (company) {
    const companyNorm = company.toLowerCase();
    const idx = lines.findIndex(
      (l) => l.toLowerCase() === companyNorm || l.toLowerCase().includes(companyNorm),
    );
    if (idx >= 0) start = idx + 1;
  }

  for (let i = start; i < lines.length; i++) {
    const line = lines[i]!;
    if (line.length < 3 || line.length > 140) continue;
    if (/[·•]/.test(line) && /\b(ago|applicant|clicked apply|promoted)\b/i.test(line)) {
      continue;
    }
    if (
      /^(remote|on-?site|hybrid|full-?time|part-?time|contract|easy apply|saved|apply|promoted|actively reviewing)/i.test(
        line,
      )
    ) {
      continue;
    }
    if (looksLikeCompensation(line)) continue;
    if (company && line.toLowerCase() === company.toLowerCase()) continue;
    return line.replace(/\s+with\s+verification\b/gi, '').replace(/\s+/g, ' ').trim();
  }
  return null;
}

function extractLocationFromHeader(text: string, postedDateText: string | null): string | null {
  for (const part of text.split(/[·•|\n]+/)) {
    const label = part.trim();
    if (!label || label.length > 80) continue;
    if (postedDateText && label.toLowerCase().includes(postedDateText.toLowerCase())) continue;
    if (/clicked\s+apply/i.test(label) || /\bapplicants?\b/i.test(label)) continue;
    if (/^(promoted|actively reviewing|responses managed)/i.test(label)) continue;
    if (looksLikeCompensation(label)) continue;
    if (/^(remote|on-?site|hybrid)$/i.test(label)) return label;
    // City / region lines usually have a comma or "United States" / "Area"
    if (
      /,/i.test(label) ||
      /\b(united states|area|metro|county|remote)\b/i.test(label)
    ) {
      return label;
    }
  }
  return null;
}

function extractCompensationFromHeader(topCard: Element, headerText: string): string | null {
  const insightNodes = topCard.querySelectorAll(
    [
      '.job-details-jobs-unified-top-card__job-insight',
      '.jobs-unified-top-card__job-insight',
      '[class*="job-insight"]',
      'li',
      'span',
    ].join(','),
  );
  for (const el of Array.from(insightNodes)) {
    if (el.children.length > 0 && el.querySelector('span, strong')) {
      // Prefer leaf-ish text
    }
    const label = normalizeText(el.textContent);
    if (!label || label.length > 80) continue;
    if (looksLikeCompensation(label)) return label;
  }

  for (const part of headerText.split(/[·•|\n]+/)) {
    const label = part.trim();
    if (label && looksLikeCompensation(label)) return label;
  }
  return null;
}

/** Posted / clicks / remote / location / pay from the open job details header. */
function extractOpenJobMeta(root: Element): {
  postedDateText: string | null;
  applyCount: number | null;
  remote: boolean | null;
  location: string | null;
  compensationText: string | null;
  headerText: string;
  rawPasteJd: string;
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

  // Prefer compact header slices only (not left-rail / full page).
  const headerBits = [
    elementText(tertiary),
    elementText(primary),
    elementText(topCard).slice(0, 1200),
  ].filter((s) => s.length > 0);
  const text = headerBits.join('\n');

  const postedMatch = text.match(
    /\b((?:reposted\s+)?(?:\d+\s+(?:minute|minutes|hour|hours|day|days|week|weeks|month|months|year|years)\s+ago)|(?:just now)|(?:today)|(?:yesterday))\b/i,
  );
  const postedDateText = postedMatch?.[1]?.trim() ?? null;

  const applyCount = extractApplyCountFromHeader(topCard, tertiary, primary);
  const location = extractLocationFromHeader(text, postedDateText);
  const compensationText = extractCompensationFromHeader(topCard, text);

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
  if (remote === null && location && /^remote\b/i.test(location)) remote = true;

  const rawPasteJd = [
    `applyCount=${applyCount ?? 'null'}`,
    `postedDateText=${postedDateText ?? 'null'}`,
    `remote=${remote ?? 'null'}`,
    `location=${location ?? 'null'}`,
    `compensationText=${compensationText ?? 'null'}`,
    '---',
    text.slice(0, 2000),
  ].join('\n');

  return {
    postedDateText,
    applyCount,
    remote,
    location,
    compensationText,
    headerText: text,
    rawPasteJd,
  };
}

function captureOpenJobDescription(): {
  linkedInJobId: string | null;
  jobDescription: string | null;
  jobTitle: string | null;
  company: string | null;
  location: string | null;
  compensationText: string | null;
  postedDateText: string | null;
  applyCount: number | null;
  remote: boolean | null;
  rawPasteJd: string | null;
  error?: string;
} {
  const empty = {
    linkedInJobId: null as string | null,
    jobDescription: null as string | null,
    jobTitle: null as string | null,
    company: null as string | null,
    location: null as string | null,
    compensationText: null as string | null,
    postedDateText: null as string | null,
    applyCount: null as number | null,
    remote: null as boolean | null,
    rawPasteJd: null as string | null,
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

  const titleNode = queryFirst(root, [
    '.job-details-jobs-unified-top-card__job-title a',
    '.job-details-jobs-unified-top-card__job-title h1',
    '.job-details-jobs-unified-top-card__job-title',
    '.jobs-unified-top-card__job-title a',
    '.jobs-unified-top-card__job-title',
    'h1.t-24 a',
    'h1.t-24',
    'h1 a',
    'h1',
  ]);
  let title = normalizeText(titleNode?.textContent) ?? null;
  if (title) {
    title = title
      .replace(/\s+with\s+verification\b/gi, '')
      .replace(/\s+/g, ' ')
      .trim();
  }

  const company =
    normalizeText(
      queryFirst(root, [
        '.job-details-jobs-unified-top-card__company-name a',
        '.job-details-jobs-unified-top-card__company-name',
        '.jobs-unified-top-card__company-name a',
        '.jobs-unified-top-card__company-name',
        'a[href*="/company/"]',
      ])?.textContent,
    ) ?? null;

  const meta = extractOpenJobMeta(root);
  if (!title) {
    // DOM title nodes often miss on LinkedIn variants; header is "Company\nTitle\nLocation · …"
    title = extractTitleFromHeaderText(meta.headerText, company);
  }

  return {
    linkedInJobId,
    jobDescription,
    jobTitle: title,
    company,
    location: meta.location,
    compensationText: meta.compensationText,
    postedDateText: meta.postedDateText,
    applyCount: meta.applyCount,
    remote: meta.remote,
    rawPasteJd: meta.rawPasteJd,
  };
}

function showToast(message: string, ok: boolean): void {
  const existing = document.getElementById('jobgrid-toast');
  if (existing) existing.remove();

  const long = message.length > 120 || message.includes('\n');
  const toast = document.createElement('div');
  toast.id = 'jobgrid-toast';
  toast.textContent = message;
  toast.setAttribute('role', 'status');
  Object.assign(toast.style, {
    position: 'fixed',
    right: '16px',
    bottom: '16px',
    zIndex: '2147483647',
    maxWidth: long ? '440px' : '360px',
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
  window.setTimeout(() => toast.remove(), long ? TOAST_MS_LONG : TOAST_MS);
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
          const captured = capturePageHtml();
          sendResponse({
            ok: true,
            message: 'Captured page HTML.',
            detail: captured,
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
