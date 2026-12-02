import {
  DEFAULT_ENVIRONMENTS,
  DEFAULT_STORE,
  type EnvironmentMode,
  type EnvEndpointSettings,
  type ExtensionSettings,
  type ExtensionSettingsStore,
} from './types';

const STORAGE_KEY = 'jobgridSettings';

function normalizeEndpoint(value: Partial<EnvEndpointSettings> | undefined, fallback: EnvEndpointSettings): EnvEndpointSettings {
  return {
    apiBaseUrl: (value?.apiBaseUrl ?? fallback.apiBaseUrl).trim().replace(/\/$/, ''),
    apiKey: (value?.apiKey ?? fallback.apiKey).trim(),
  };
}

function normalizeStore(raw: unknown): ExtensionSettingsStore {
  const value = (raw ?? {}) as Partial<ExtensionSettingsStore> & Partial<EnvEndpointSettings>;

  // Migrate legacy single-endpoint shape { apiBaseUrl, apiKey }.
  const legacyUrl = typeof value.apiBaseUrl === 'string' ? value.apiBaseUrl : null;
  const legacyKey = typeof value.apiKey === 'string' ? value.apiKey : null;

  const environments = value.environments ?? {
    dev: legacyUrl
      ? { apiBaseUrl: legacyUrl, apiKey: legacyKey ?? DEFAULT_ENVIRONMENTS.dev.apiKey }
      : DEFAULT_ENVIRONMENTS.dev,
    prod: DEFAULT_ENVIRONMENTS.prod,
  };

  const activeEnvironment: EnvironmentMode =
    value.activeEnvironment === 'prod' || value.activeEnvironment === 'dev'
      ? value.activeEnvironment
      : DEFAULT_STORE.activeEnvironment;

  return {
    activeEnvironment,
    environments: {
      dev: normalizeEndpoint(environments.dev, DEFAULT_ENVIRONMENTS.dev),
      prod: normalizeEndpoint(environments.prod, DEFAULT_ENVIRONMENTS.prod),
    },
  };
}

export function activeSettingsFromStore(store: ExtensionSettingsStore): ExtensionSettings {
  const endpoint = store.environments[store.activeEnvironment];
  return {
    activeEnvironment: store.activeEnvironment,
    apiBaseUrl: endpoint.apiBaseUrl,
    apiKey: endpoint.apiKey,
  };
}

export async function loadStore(): Promise<ExtensionSettingsStore> {
  const stored = await chrome.storage.sync.get(STORAGE_KEY);
  return normalizeStore(stored[STORAGE_KEY]);
}

export async function loadSettings(): Promise<ExtensionSettings> {
  return activeSettingsFromStore(await loadStore());
}

export async function saveStore(store: ExtensionSettingsStore): Promise<ExtensionSettingsStore> {
  const normalized = normalizeStore(store);
  await chrome.storage.sync.set({ [STORAGE_KEY]: normalized });
  return normalized;
}
