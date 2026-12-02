import type { ExtensionRequest, ExtensionResponse } from './types';

export function sendToBackground(message: ExtensionRequest): Promise<ExtensionResponse> {
  return chrome.runtime.sendMessage(message);
}

export async function sendToActiveTab(
  message: ExtensionRequest,
): Promise<ExtensionResponse> {
  const [tab] = await chrome.tabs.query({ active: true, currentWindow: true });
  if (!tab?.id) {
    return { ok: false, error: 'No active tab.' };
  }
  try {
    return await chrome.tabs.sendMessage(tab.id, message);
  } catch {
    return {
      ok: false,
      error: 'Open a LinkedIn jobs page first (https://www.linkedin.com/jobs/...).',
    };
  }
}
