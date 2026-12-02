import { sendToBackground } from './messages';
import {
  DEFAULT_STORE,
  type EnvironmentMode,
  type ExtensionSettingsStore,
} from './types';

const form = document.getElementById('settingsForm') as HTMLFormElement;
const statusEl = document.getElementById('status') as HTMLParagraphElement;
const resetBtn = document.getElementById('resetDefaults') as HTMLButtonElement;
const devApiBaseUrl = document.getElementById('devApiBaseUrl') as HTMLInputElement;
const devApiKey = document.getElementById('devApiKey') as HTMLInputElement;
const prodApiBaseUrl = document.getElementById('prodApiBaseUrl') as HTMLInputElement;
const prodApiKey = document.getElementById('prodApiKey') as HTMLInputElement;

function selectedEnvironment(): EnvironmentMode {
  const checked = form.querySelector<HTMLInputElement>(
    'input[name="activeEnvironment"]:checked',
  );
  return checked?.value === 'prod' ? 'prod' : 'dev';
}

function setSelectedEnvironment(mode: EnvironmentMode): void {
  const input = form.querySelector<HTMLInputElement>(
    `input[name="activeEnvironment"][value="${mode}"]`,
  );
  if (input) input.checked = true;
  highlightActive(mode);
}

function highlightActive(mode: EnvironmentMode): void {
  for (const card of Array.from(form.querySelectorAll<HTMLElement>('.env-card'))) {
    card.classList.toggle('is-active', card.dataset.env === mode);
  }
}

function fill(store: ExtensionSettingsStore): void {
  setSelectedEnvironment(store.activeEnvironment);
  devApiBaseUrl.value = store.environments.dev.apiBaseUrl;
  devApiKey.value = store.environments.dev.apiKey;
  prodApiBaseUrl.value = store.environments.prod.apiBaseUrl;
  prodApiKey.value = store.environments.prod.apiKey;
}

function readStore(): ExtensionSettingsStore {
  return {
    activeEnvironment: selectedEnvironment(),
    environments: {
      dev: {
        apiBaseUrl: devApiBaseUrl.value,
        apiKey: devApiKey.value,
      },
      prod: {
        apiBaseUrl: prodApiBaseUrl.value,
        apiKey: prodApiKey.value,
      },
    },
  };
}

function setStatus(text: string, ok = false): void {
  statusEl.textContent = text;
  statusEl.classList.toggle('is-ok', ok);
}

async function load(): Promise<void> {
  const response = await sendToBackground({ type: 'GET_SETTINGS' });
  if (!response.ok || !response.store) {
    setStatus(response.ok ? 'Unexpected response.' : response.error);
    fill(DEFAULT_STORE);
    return;
  }
  fill(response.store);
  setStatus(`Using ${response.store.activeEnvironment}.`, true);
}

form.addEventListener('change', (event) => {
  const target = event.target as HTMLInputElement | null;
  if (target?.name === 'activeEnvironment') {
    highlightActive(selectedEnvironment());
  }
});

form.addEventListener('submit', (event) => {
  event.preventDefault();
  void (async () => {
    const response = await sendToBackground({
      type: 'SAVE_SETTINGS',
      store: readStore(),
    });
    if (!response.ok || !response.store) {
      setStatus(response.ok ? 'Save failed.' : response.error);
      return;
    }
    fill(response.store);
    setStatus(`Saved. Active: ${response.store.activeEnvironment}.`, true);
  })();
});

resetBtn.addEventListener('click', () => {
  fill(DEFAULT_STORE);
  setStatus('Defaults filled — click Save to persist.');
});

void load();
