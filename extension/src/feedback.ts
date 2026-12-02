const BADGE_CLEAR_MS = 3000;

export async function showBadge(ok: boolean): Promise<void> {
  const text = ok ? 'OK' : 'ERR';
  const color = ok ? '#065f46' : '#b91c1c';
  try {
    await chrome.action.setBadgeText({ text });
    await chrome.action.setBadgeBackgroundColor({ color });
  } catch {
    // ignore badge failures (no action context)
  }

  setTimeout(() => {
    void chrome.action.setBadgeText({ text: '' });
  }, BADGE_CLEAR_MS);
}
