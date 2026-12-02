import type {
  ExtensionSettings,
  ImportResponse,
  JobDto,
  JobUpdateRequest,
  ParseResponse,
} from './types';

export class ApiError extends Error {
  constructor(
    message: string,
    readonly status: number,
  ) {
    super(message);
    this.name = 'ApiError';
  }
}

async function request<T>(
  settings: ExtensionSettings,
  path: string,
  init: RequestInit = {},
): Promise<T> {
  const headers = new Headers(init.headers);
  headers.set('Content-Type', 'application/json');
  if (settings.apiKey) {
    headers.set('X-Api-Key', settings.apiKey);
  }

  const response = await fetch(`${settings.apiBaseUrl}${path}`, {
    ...init,
    headers,
  });

  if (!response.ok) {
    let detail = '';
    try {
      const body = (await response.json()) as { error?: string };
      detail = body.error ? `: ${body.error}` : '';
    } catch {
      detail = ` (${response.status})`;
    }
    throw new ApiError(`API ${path} failed${detail}`, response.status);
  }

  return (await response.json()) as T;
}

export function parseHtml(settings: ExtensionSettings, text: string): Promise<ParseResponse> {
  return request<ParseResponse>(settings, '/api/parse', {
    method: 'POST',
    body: JSON.stringify({ text }),
  });
}

export function importJobs(
  settings: ExtensionSettings,
  jobs: JobDto[],
): Promise<ImportResponse> {
  return request<ImportResponse>(settings, '/api/jobs/import', {
    method: 'POST',
    body: JSON.stringify({ jobs }),
  });
}

export function updateJob(
  settings: ExtensionSettings,
  linkedInJobId: string,
  patch: JobUpdateRequest,
): Promise<JobDto> {
  return request<JobDto>(
    settings,
    `/api/jobs/${encodeURIComponent(linkedInJobId)}`,
    {
      method: 'POST',
      body: JSON.stringify(patch),
    },
  );
}
