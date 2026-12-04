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
  compSpecified?: string | null;
  compMin?: number | null;
  compMax?: number | null;
  resumeUsed?: string | null;
  applied: boolean;
  appliedAt?: string | null;
  ignored: boolean;
  ignoredAt?: string | null;
  rating?: number | null;
  cmScore?: number | null;
  remote: boolean;
  applyCount: number;
  jobDescription?: string | null;
  jobDescriptionCapturedAt?: string | null;
  createdAt?: string | null;
  rawPaste?: string | null;
  /** Header capture from Save open job description (for Apps/posted debugging). */
  rawPasteJd?: string | null;
  /** Monotonic id assigned on Import Jobs; shared by every job in that import. */
  importBatchId?: number | null;
}

export interface PreviewJob extends JobDto {
  id: string;
  selected: boolean;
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

export interface DeleteJobResponse {
  deleted: boolean;
  linkedInJobId: string;
}

export interface DeleteBatchResponse {
  deleted: number;
  importBatchId: number;
}

export interface JobsListResponse {
  jobs: JobDto[];
  count: number;
}

export interface IgnoreWithoutDescriptionResponse {
  ignored: number;
}

/** Optional fields for POST /api/jobs/{linkedInJobId}. Omitted keys are left unchanged. */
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
