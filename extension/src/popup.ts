import { sendToBackground } from './messages';

const statusEl = document.getElementById('status') as HTMLParagraphElement;
const shortcutsEl = document.getElementById('shortcuts') as HTMLPreElement;
const importBtn = document.getElementById('importJobs') as HTMLButtonElement;
const saveBtn = document.getElementById('saveDescription') as HTMLButtonElement;
const optionsBtn = document.getElementById('openOptions') as HTMLButtonElement;
const shortcutsBtn = document.getElementById('openShortcuts') as HTMLButtonElement;

function setStatus(text: string, kind: 'ok' | 'error' | 'plain' = 'plain'): void {
  statusEl.textContent = text;
  statusEl.classList.toggle('is-error', kind === 'error');
  statusEl.classList.toggle('is-ok', kind === 'ok');
}

function formatShortcut(shortcut: string | undefined): string {
  if (!shortcut) return '(not set — click Keyboard shortcuts…)';
  return shortcut;
}

async function refreshShortcutHelp(): Promise<void> {
  const commands = await chrome.commands.getAll();
  const importCmd = commands.find((c) => c.name === 'import-jobs');
  const saveCmd = commands.find((c) => c.name === 'save-description');
  const lines = [
    `Import: ${formatShortcut(importCmd?.shortcut)}`,
    `Save description: ${formatShortcut(saveCmd?.shortcut)}`,
    '',
    'On LinkedIn jobs pages, Ctrl+Shift+A / Ctrl+Shift+S also work in-page.',
    'Windows often blocks Alt+Shift for language switching.',
  ];
  shortcutsEl.textContent = lines.join('\n');
}

async function run(
  button: HTMLButtonElement,
  type: 'IMPORT_PAGE_JOBS' | 'SAVE_OPEN_DESCRIPTION',
): Promise<void> {
  button.disabled = true;
  setStatus('Working…');
  try {
    const response = await sendToBackground({ type });
    if (!response.ok) {
      setStatus(response.error, 'error');
      return;
    }
    setStatus(response.message ?? 'Done.', 'ok');
  } catch (err) {
    setStatus(err instanceof Error ? err.message : String(err), 'error');
  } finally {
    button.disabled = false;
  }
}

importBtn.addEventListener('click', () => {
  void run(importBtn, 'IMPORT_PAGE_JOBS');
});

saveBtn.addEventListener('click', () => {
  void run(saveBtn, 'SAVE_OPEN_DESCRIPTION');
});

optionsBtn.addEventListener('click', () => {
  chrome.runtime.openOptionsPage();
});

shortcutsBtn.addEventListener('click', () => {
  chrome.tabs.create({ url: 'chrome://extensions/shortcuts' });
});

void refreshShortcutHelp();
