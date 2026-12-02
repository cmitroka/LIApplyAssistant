import { Component, computed, inject, OnInit, signal } from '@angular/core';
import { JobDto, JobUpdateRequest } from '../../models/job';
import { ApiService } from '../../services/api.service';

type SortKey =
  | 'jobTitle'
  | 'company'
  | 'location'
  | 'viewed'
  | 'postedDateText'
  | 'isTopApplicant'
  | 'rating'
  | 'remote'
  | 'applyCount'
  | 'resumeUsed'
  | 'applied'
  | 'appliedAt'
  | 'ignored'
  | 'ignoredAt'
  | 'age'
  | 'importBatchId';

const RATING_OPTIONS = [1, 2, 3, 4, 5, 6, 7, 8, 9, 10] as const;

type FilterMode = 'explore' | 'all';

@Component({
  selector: 'app-job-grid',
  standalone: true,
  templateUrl: './job-grid.component.html',
  styleUrl: './job-grid.component.scss',
})
export class JobGridComponent implements OnInit {
  private readonly api = inject(ApiService);

  readonly jobs = signal<JobDto[]>([]);
  readonly loading = signal(false);
  readonly error = signal<string | null>(null);
  readonly togglingKey = signal<string | null>(null);
  readonly sortKey = signal<SortKey>('rating');
  readonly sortAsc = signal(false);
  readonly filterMode = signal<FilterMode>('all');
  readonly nowMs = signal(Date.now());
  readonly ratingOptions = RATING_OPTIONS;

  readonly exploreCount = computed(
    () => this.jobs().filter((j) => !j.applied && !j.ignored).length,
  );
  readonly appliedCount = computed(() => this.jobs().filter((j) => j.applied).length);
  readonly ignoredCount = computed(() => this.jobs().filter((j) => j.ignored).length);

  readonly visibleJobs = computed(() => {
    const mode = this.filterMode();
    const rows = this.jobs();
    if (mode === 'explore') return rows.filter((j) => !j.applied && !j.ignored);
    return rows;
  });

  readonly sortedJobs = computed(() => {
    const key = this.sortKey();
    const asc = this.sortAsc();
    const rows = [...this.visibleJobs()];
    rows.sort((a, b) => this.compare(a, b, key) * (asc ? 1 : -1));
    return rows;
  });

  ngOnInit(): void {
    this.reload();
  }

  setFilter(mode: FilterMode): void {
    this.filterMode.set(mode);
  }

  reload(): void {
    this.loading.set(true);
    this.error.set(null);
    this.nowMs.set(Date.now());
    this.api.listJobs().subscribe({
      next: (res) => {
        this.jobs.set(
          (res.jobs ?? []).map((j) => ({
            ...j,
            viewed: !!j.viewed,
            isTopApplicant: !!j.isTopApplicant,
            applied: !!j.applied,
            ignored: !!j.ignored,
            remote: !!j.remote,
            rating: j.rating ?? null,
            applyCount: Number(j.applyCount) || 0,
            importBatchId: j.importBatchId ?? null,
          })),
        );
        this.loading.set(false);
      },
      error: (err) => {
        this.loading.set(false);
        this.error.set(this.errorMessage(err, 'Failed to load jobs.'));
      },
    });
  }

  sortBy(key: SortKey): void {
    if (this.sortKey() === key) {
      this.sortAsc.update((v) => !v);
      return;
    }
    this.sortKey.set(key);
    this.sortAsc.set(key === 'jobTitle' || key === 'company' || key === 'location');
  }

  sortIndicator(key: SortKey): string {
    if (this.sortKey() !== key) return '';
    return this.sortAsc() ? ' ▲' : ' ▼';
  }

  ageLabel(job: JobDto): string {
    if (!job.createdAt) return '—';
    const created = Date.parse(job.createdAt);
    if (Number.isNaN(created)) return '—';
    const ms = Math.max(0, this.nowMs() - created);
    const minutes = Math.floor(ms / 60_000);
    if (minutes < 1) return 'just now';
    if (minutes < 60) return `${minutes}m`;
    const hours = Math.floor(minutes / 60);
    if (hours < 48) {
      const remMin = minutes % 60;
      return remMin === 0 ? `${hours}h` : `${hours}h ${remMin}m`;
    }
    const days = Math.floor(hours / 24);
    const remHours = hours % 24;
    return remHours === 0 ? `${days}d` : `${days}d ${remHours}h`;
  }

  onAppliedChange(job: JobDto, checked: boolean): void {
    if (!!job.applied === checked) return;
    this.patchJob(job, { applied: checked }, 'Could not update Applied.');
  }

  onIgnoredChange(job: JobDto, checked: boolean): void {
    if (!!job.ignored === checked) return;
    this.patchJob(job, { ignored: checked }, 'Could not update Ignored.');
  }

  setRemote(job: JobDto, remote: boolean): void {
    if (job.remote === remote) return;
    this.patchJob(job, { remote }, 'Could not update Remote.');
  }

  setRating(job: JobDto, raw: string): void {
    const rating = raw.trim() === '' ? null : Number(raw);
    if (rating !== null && (!Number.isInteger(rating) || rating < 1 || rating > 10)) return;
    if ((job.rating ?? null) === rating) return;
    this.patchJob(job, { rating }, 'Could not update Rating.');
  }

  hasDescription(job: JobDto): boolean {
    return !!job.jobDescription?.trim();
  }

  descriptionHref(job: JobDto): string {
    return `/jobs/${encodeURIComponent(job.linkedInJobId?.trim() || '')}/description`;
  }

  /** Compact 3-char label for the Resume column; full value in title. */
  resumeLabel(job: JobDto): string {
    const value = job.resumeUsed?.trim() ?? '';
    if (!value) return '—';
    return value.length <= 3 ? value : value.slice(0, 3);
  }

  deleteJob(job: JobDto): void {
    const id = job.linkedInJobId?.trim();
    if (!id || this.togglingKey()) return;
    const label = job.jobTitle?.trim() || id;
    if (!globalThis.confirm(`Delete “${label}”?`)) return;

    this.togglingKey.set(id);
    this.error.set(null);
    this.api.deleteJob(id).subscribe({
      next: () => {
        this.jobs.update((rows) => rows.filter((row) => row.linkedInJobId !== id));
        this.togglingKey.set(null);
      },
      error: (err) => {
        this.togglingKey.set(null);
        this.error.set(this.errorMessage(err, 'Could not delete job.'));
      },
    });
  }

  deleteBatch(importBatchId: number | null | undefined): void {
    if (importBatchId == null || importBatchId < 1 || this.togglingKey()) return;
    const count = this.jobs().filter((j) => j.importBatchId === importBatchId).length;
    if (
      !globalThis.confirm(
        `Delete import batch ${importBatchId} (${count} job${count === 1 ? '' : 's'})?`,
      )
    ) {
      return;
    }

    this.togglingKey.set(`batch:${importBatchId}`);
    this.error.set(null);
    this.api.deleteImportBatch(importBatchId).subscribe({
      next: () => {
        this.jobs.update((rows) => rows.filter((row) => row.importBatchId !== importBatchId));
        this.togglingKey.set(null);
      },
      error: (err) => {
        this.togglingKey.set(null);
        this.error.set(this.errorMessage(err, 'Could not delete import batch.'));
      },
    });
  }

  private patchJob(job: JobDto, patch: JobUpdateRequest, fallbackError: string): void {
    const id = job.linkedInJobId?.trim();
    if (!id || this.togglingKey()) return;

    this.togglingKey.set(id);
    this.error.set(null);
    this.api.updateJob(id, patch).subscribe({
      next: (res) => {
        this.jobs.update((rows) =>
          rows.map((row) =>
            row.linkedInJobId === (res.linkedInJobId || id)
              ? {
                  ...row,
                  ...res,
                  viewed: !!res.viewed,
                  isTopApplicant: !!res.isTopApplicant,
                  applied: !!res.applied,
                  ignored: !!res.ignored,
                  remote: !!res.remote,
                  rating: res.rating ?? null,
                  applyCount: Number(res.applyCount) || 0,
                  jobDescription: res.jobDescription ?? null,
                  jobDescriptionCapturedAt: res.jobDescriptionCapturedAt ?? null,
                  resumeUsed: res.resumeUsed ?? null,
                  jobTitle: res.jobTitle ?? row.jobTitle,
                  location: res.location ?? row.location,
                }
              : row,
          ),
        );
        this.togglingKey.set(null);
      },
      error: (err) => {
        this.togglingKey.set(null);
        this.error.set(this.errorMessage(err, fallbackError));
      },
    });
  }

  private compare(a: JobDto, b: JobDto, key: SortKey): number {
    const av = this.sortValue(a, key);
    const bv = this.sortValue(b, key);
    if (typeof av === 'number' && typeof bv === 'number') return av - bv;
    return String(av).localeCompare(String(bv), undefined, {
      sensitivity: 'base',
    });
  }

  private sortValue(job: JobDto, key: SortKey): string | number {
    switch (key) {
      case 'viewed':
        return job.viewed ? 1 : 0;
      case 'isTopApplicant':
        return job.isTopApplicant ? 1 : 0;
      case 'applied':
        return job.applied ? 1 : 0;
      case 'ignored':
        return job.ignored ? 1 : 0;
      case 'remote':
        return job.remote ? 1 : 0;
      case 'applyCount':
        return job.applyCount || 0;
      case 'rating':
        return job.rating ?? 0;
      case 'appliedAt':
        return job.appliedAt ? Date.parse(job.appliedAt) || 0 : 0;
      case 'ignoredAt':
        return job.ignoredAt ? Date.parse(job.ignoredAt) || 0 : 0;
      case 'age':
        return job.createdAt ? Date.parse(job.createdAt) || 0 : 0;
      case 'importBatchId':
        return job.importBatchId ?? 0;
      case 'jobTitle':
        return job.jobTitle ?? '';
      case 'company':
        return job.company ?? '';
      case 'location':
        return job.location ?? '';
      case 'postedDateText':
        return job.postedDateText ?? '';
      case 'resumeUsed':
        return job.resumeUsed ?? '';
      default:
        return '';
    }
  }

  private errorMessage(err: unknown, fallback: string): string {
    if (err && typeof err === 'object' && 'error' in err) {
      const body = (err as { error?: { error?: string } | string }).error;
      if (typeof body === 'string' && body.trim()) return body;
      if (body && typeof body === 'object' && body.error) return body.error;
    }
    if (err && typeof err === 'object' && 'message' in err) {
      const msg = (err as { message?: string }).message;
      if (msg) return msg;
    }
    return fallback;
  }
}
