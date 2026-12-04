/** Mirrors web/src/app/models/job.ts — keep fields in sync manually. */

export interface JobDto {
  linkedInJobId?: string | null;
  jobTitle?: string | null;
  company?: string | null;
  location?: string | null;
  viewed: boolean;
  postedDateText?: string | null;
  postedDate?: string | null;
  isTopApplicant: boolean;
  applyUrl?: string | null;
  compensationText?: string | null;
  applied: boolean;
  ignored: boolean;
  rating?: number | null;
  cmScore?: number | null;
  remote: boolean;
  applyCount: number;
  jobDescription?: string | null;
  rawPaste?: string | null;
  rawPasteJd?: string | null;
  importBatchId?: number | null;
  compMin?: number | null;
  compMax?: number | null;
}

export interface ParseResponse {
  jobs: JobDto[];
  count: number;
  source?: 'html' | 'text';
}

export interface ImportResponse {
  added: number;
  updated: number;
  skipped: number;
  total: number;
  importBatchId: number;
  errors: { linkedInJobId?: string; jobTitle?: string; error: string }[];
}

export interface JobUpdateRequest {
  applied?: boolean;
  ignored?: boolean;
  remote?: boolean;
  applyCount?: number;
  rating?: number | null;
  cmScore?: number | null;
  jobDescription?: string | null;
  postedDateText?: string | null;
  resumeUsed?: string | null;
  jobTitle?: string | null;
  company?: string | null;
  location?: string | null;
  compensationText?: string | null;
  rawPaste?: string | null;
  rawPasteJd?: string | null;
}

export type EnvironmentMode = 'dev' | 'prod';

export interface EnvEndpointSettings {
  apiBaseUrl: string;
  apiKey: string;
}

/** Full options store: chosen environment + per-environment credentials. */
export interface ExtensionSettingsStore {
  activeEnvironment: EnvironmentMode;
  environments: Record<EnvironmentMode, EnvEndpointSettings>;
}

/** Active endpoint settings used for API calls. */
export interface ExtensionSettings extends EnvEndpointSettings {
  activeEnvironment: EnvironmentMode;
}

export const DEFAULT_ENVIRONMENTS: Record<EnvironmentMode, EnvEndpointSettings> = {
  dev: {
    apiBaseUrl: 'http://127.0.0.1:5088',
    apiKey: 'dev-key',
  },
  prod: {
    apiBaseUrl: 'https://mango-meadow-046541c0f.4.azurestaticapps.net',
    apiKey: 'mitrokatest',
  },
};

export const DEFAULT_STORE: ExtensionSettingsStore = {
  activeEnvironment: 'dev',
  environments: {
    dev: { ...DEFAULT_ENVIRONMENTS.dev },
    prod: { ...DEFAULT_ENVIRONMENTS.prod },
  },
};

export type ExtensionRequest =
  | { type: 'GET_SETTINGS' }
  | { type: 'SAVE_SETTINGS'; store: ExtensionSettingsStore }
  | { type: 'IMPORT_PAGE_JOBS' }
  | { type: 'SAVE_OPEN_DESCRIPTION' }
  | { type: 'PING_CONTENT' }
  | { type: 'SHOW_TOAST'; message: string; ok: boolean };

export type ExtensionResponse =
  | {
      ok: true;
      message?: string;
      settings?: ExtensionSettings;
      store?: ExtensionSettingsStore;
      detail?: unknown;
    }
  | { ok: false; error: string };
