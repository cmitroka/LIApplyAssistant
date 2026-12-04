import { Component, computed, DestroyRef, inject, OnInit, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { filter, fromEvent, interval, merge } from 'rxjs';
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
  | 'cmScore'
  | 'remote'
  | 'applyCount'
  | 'resumeUsed'
  | 'applied'
  | 'appliedAt'
  | 'ignored'
  | 'ignoredAt'
  | 'age'
  | 'importBatchId';

type ColumnId =
  | 'jobTitle'
  | 'link'
  | 'applyCount'
  | 'company'
  | 'location'
  | 'age'
  | 'importBatchId'
  | 'postedDateText'
  | 'isTopApplicant'
  | 'remote'
  | 'rating'
  | 'cmScore'
  | 'resumeUsed'
  | 'applied'
  | 'ignored'
  | 'actions';

interface ColumnDef {
  id: ColumnId;
  label: string;
  sortKey?: SortKey;
  defaultVisible: boolean;
}

interface GridLayout {
  order: ColumnId[];
  visible: Partial<Record<ColumnId, boolean>>;
  sortKey: SortKey;
  sortAsc: boolean;
  filterMode: FilterMode;
}

const LAYOUT_STORAGE_KEY = 'jobgrid.layout.v1';

const COLUMN_DEFS: ColumnDef[] = [
  { id: 'jobTitle', label: 'Job title', sortKey: 'jobTitle', defaultVisible: true },
  { id: 'link', label: 'Link', defaultVisible: true },
  { id: 'applyCount', label: 'Apps', sortKey: 'applyCount', defaultVisible: true },
  { id: 'company', label: 'Company', sortKey: 'company', defaultVisible: true },
  { id: 'location', label: 'Location', sortKey: 'location', defaultVisible: true },
  { id: 'age', label: 'Age', sortKey: 'age', defaultVisible: true },
  { id: 'importBatchId', label: 'Batch', sortKey: 'importBatchId', defaultVisible: true },
  { id: 'postedDateText', label: 'Posted', sortKey: 'postedDateText', defaultVisible: true },
  { id: 'isTopApplicant', label: 'Top', sortKey: 'isTopApplicant', defaultVisible: true },
  { id: 'remote', label: 'Remote', sortKey: 'remote', defaultVisible: true },
  { id: 'rating', label: 'Rating', sortKey: 'rating', defaultVisible: true },
  { id: 'cmScore', label: 'CMScore', sortKey: 'cmScore', defaultVisible: true },
  { id: 'resumeUsed', label: 'Resume', sortKey: 'resumeUsed', defaultVisible: true },
  { id: 'applied', label: 'Applied', sortKey: 'applied', defaultVisible: true },
  { id: 'ignored', label: 'Ignore', sortKey: 'ignored', defaultVisible: true },
  { id: 'actions', label: 'Del', defaultVisible: true },
];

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
  private readonly destroyRef = inject(DestroyRef);
  private draggingColumnId: ColumnId | null = null;
  private descriptionSyncInFlight = false;

  readonly jobs = signal<JobDto[]>([]);
  readonly loading = signal(false);
  readonly error = signal<string | null>(null);
  readonly togglingKey = signal<string | null>(null);
  readonly sortKey = signal<SortKey>('rating');
  readonly sortAsc = signal(false);
  readonly filterMode = signal<FilterMode>('all');
  readonly nowMs = signal(Date.now());
  readonly ratingOptions = RATING_OPTIONS;
  readonly columnsOpen = signal(false);
  readonly dragOverColumnId = signal<ColumnId | null>(null);
  readonly columnOrder = signal<ColumnId[]>(COLUMN_DEFS.map((c) => c.id));
  readonly columnVisible = signal<Record<ColumnId, boolean>>(
    Object.fromEntries(COLUMN_DEFS.map((c) => [c.id, c.defaultVisible])) as Record<
      ColumnId,
      boolean
    >,
  );

  readonly columnCatalog = COLUMN_DEFS;

  readonly visibleColumns = computed(() => {
    const order = this.columnOrder();
    const visible = this.columnVisible();
    const byId = new Map(COLUMN_DEFS.map((c) => [c.id, c]));
    return order.map((id) => byId.get(id)!).filter((c) => c && visible[c.id] !== false);
  });

  readonly exploreCount = computed(
    () => this.jobs().filter((j) => !j.applied && !j.ignored).length,
  );
  readonly appliedCount = computed(() => this.jobs().filter((j) => j.applied).length);
  readonly ignoredCount = computed(() => this.jobs().filter((j) => j.ignored).length);
  readonly missingDescriptionCount = computed(
    () => this.jobs().filter((j) => !j.ignored && !j.jobDescription?.trim()).length,
  );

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
    this.restoreLayout();
    this.reload();
    this.startDescriptionPresenceSync();
  }

  setFilter(mode: FilterMode): void {
    this.filterMode.set(mode);
    this.persistLayout();
  }

  reload(): void {
    this.loading.set(true);
    this.error.set(null);
    this.nowMs.set(Date.now());
    this.api.listJobs().subscribe({
      next: (res) => {
        const normalized = (res.jobs ?? []).map((j) => this.normalizeJob(j));
        this.jobs.set(normalized);
        this.loading.set(false);
      },
      error: (err) => {
        this.loading.set(false);
        this.error.set(this.errorMessage(err, 'Failed to load jobs.'));
      },
    });
  }

  /** Poll / focus-sync so the description icon appears right after extension save. */
  private startDescriptionPresenceSync(): void {
    const tick$ = interval(2000);
    const resume$ =
      typeof document === 'undefined'
        ? tick$
        : merge(
            tick$,
            fromEvent(document, 'visibilitychange').pipe(
              filter(() => document.visibilityState === 'visible'),
            ),
          );

    resume$
      .pipe(
        filter(() => typeof document === 'undefined' || document.visibilityState === 'visible'),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe(() => this.syncDescriptionPresence());
  }

  private syncDescriptionPresence(): void {
    if (this.descriptionSyncInFlight || this.loading() || this.togglingKey()) return;
    if (this.missingDescriptionCount() === 0) return;

    this.descriptionSyncInFlight = true;
    this.api.listJobs().subscribe({
      next: (res) => {
        this.descriptionSyncInFlight = false;
        if (this.togglingKey()) return;
        const incoming = (res.jobs ?? []).map((j) => this.normalizeJob(j));
        this.jobs.update((rows) => this.mergeNewlySavedDescriptions(rows, incoming));
      },
      error: () => {
        this.descriptionSyncInFlight = false;
      },
    });
  }

  private normalizeJob(j: JobDto): JobDto {
    return {
      ...j,
      viewed: !!j.viewed,
      isTopApplicant: !!j.isTopApplicant,
      applied: !!j.applied,
      ignored: !!j.ignored,
      remote: !!j.remote,
      rating: j.rating ?? null,
      cmScore: j.cmScore ?? null,
      applyCount: Number(j.applyCount) || 0,
      importBatchId: j.importBatchId ?? null,
      compMin: j.compMin ?? null,
      compMax: j.compMax ?? null,
      jobDescription: j.jobDescription ?? null,
      jobDescriptionCapturedAt: j.jobDescriptionCapturedAt ?? null,
    };
  }

  private mergeNewlySavedDescriptions(rows: JobDto[], incoming: JobDto[]): JobDto[] {
    const byId = new Map(incoming.map((j) => [j.linkedInJobId, j]));
    let changed = false;
    const merged = rows.map((row) => {
      const next = byId.get(row.linkedInJobId);
      if (!next) return row;
      if (row.jobDescription?.trim() || !next.jobDescription?.trim()) return row;

      changed = true;
      return {
        ...row,
        jobDescription: next.jobDescription,
        jobDescriptionCapturedAt: next.jobDescriptionCapturedAt ?? null,
        jobTitle: next.jobTitle ?? row.jobTitle,
        company: next.company ?? row.company,
        location: next.location ?? row.location,
        compensationText: next.compensationText ?? row.compensationText,
        compMin: next.compMin ?? row.compMin ?? null,
        compMax: next.compMax ?? row.compMax ?? null,
        applyCount: Number(next.applyCount) || row.applyCount || 0,
        postedDateText: next.postedDateText ?? row.postedDateText,
        remote: !!next.remote,
      };
    });
    return changed ? merged : rows;
  }

  sortBy(key: SortKey): void {
    if (this.sortKey() === key) {
      this.sortAsc.update((v) => !v);
    } else {
      this.sortKey.set(key);
      this.sortAsc.set(key === 'jobTitle' || key === 'company' || key === 'location');
    }
    this.persistLayout();
  }

  sortIndicator(key: SortKey): string {
    if (this.sortKey() !== key) return '';
    return this.sortAsc() ? ' ▲' : ' ▼';
  }

  toggleColumnsPanel(): void {
    this.columnsOpen.update((v) => !v);
  }

  isColumnVisible(id: ColumnId): boolean {
    return this.columnVisible()[id] !== false;
  }

  setColumnVisible(id: ColumnId, visible: boolean): void {
    const current = this.columnVisible();
    if (!visible) {
      const remaining = COLUMN_DEFS.filter((c) => c.id !== id && current[c.id] !== false).length;
      if (remaining === 0) return;
    }
    this.columnVisible.set({ ...current, [id]: visible });
    this.persistLayout();
  }

  onColumnDragStart(event: DragEvent, id: ColumnId): void {
    this.draggingColumnId = id;
    event.dataTransfer?.setData('text/plain', id);
    if (event.dataTransfer) event.dataTransfer.effectAllowed = 'move';
    const row = event.currentTarget as HTMLElement | null;
    row?.classList.add('is-dragging');
  }

  onColumnDragEnd(event: DragEvent): void {
    this.draggingColumnId = null;
    this.dragOverColumnId.set(null);
    (event.currentTarget as HTMLElement | null)?.classList.remove('is-dragging');
  }

  onColumnDragOver(event: DragEvent, id: ColumnId): void {
    if (!this.draggingColumnId || this.draggingColumnId === id) return;
    event.preventDefault();
    if (event.dataTransfer) event.dataTransfer.dropEffect = 'move';
    if (this.dragOverColumnId() !== id) this.dragOverColumnId.set(id);
  }

  onColumnDragLeave(id: ColumnId): void {
    if (this.dragOverColumnId() === id) this.dragOverColumnId.set(null);
  }

  onColumnDrop(event: DragEvent, targetId: ColumnId): void {
    event.preventDefault();
    const sourceId =
      (event.dataTransfer?.getData('text/plain') as ColumnId | '') || this.draggingColumnId;
    this.draggingColumnId = null;
    this.dragOverColumnId.set(null);
    if (!sourceId || sourceId === targetId) return;

    const order = [...this.columnOrder()];
    const from = order.indexOf(sourceId);
    const to = order.indexOf(targetId);
    if (from < 0 || to < 0) return;
    order.splice(from, 1);
    order.splice(to, 0, sourceId);
    this.columnOrder.set(order);
    this.persistLayout();
  }

  isColumnDragOver(id: ColumnId): boolean {
    return this.dragOverColumnId() === id;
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

  setCMScore(job: JobDto, raw: string): void {
    const trimmed = raw.trim();
    const cmScore = trimmed === '' ? null : Number(trimmed);
    if (cmScore !== null && (!Number.isInteger(cmScore) || cmScore < 1 || cmScore > 100)) return;
    if ((job.cmScore ?? null) === cmScore) return;
    this.patchJob(job, { cmScore }, 'Could not update CMScore.');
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

  ignoreJobsWithoutDescription(): void {
    const count = this.missingDescriptionCount();
    if (count === 0 || this.togglingKey()) return;
    if (
      !globalThis.confirm(`Ignore ${count} job${count === 1 ? '' : 's'} that have no description?`)
    ) {
      return;
    }

    this.togglingKey.set('ignore-no-desc');
    this.error.set(null);
    this.api.ignoreWithoutDescription().subscribe({
      next: (res) => {
        this.togglingKey.set(null);
        this.reload();
        if (res.ignored === 0) {
          this.error.set('No jobs without a description were updated.');
        }
      },
      error: (err) => {
        this.togglingKey.set(null);
        this.error.set(this.errorMessage(err, 'Could not ignore jobs without description.'));
      },
    });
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

  private restoreLayout(): void {
    try {
      const raw = globalThis.localStorage?.getItem(LAYOUT_STORAGE_KEY);
      if (!raw) return;
      const parsed = JSON.parse(raw) as Partial<GridLayout>;
      const known = new Set(COLUMN_DEFS.map((c) => c.id));
      if (Array.isArray(parsed.order)) {
        const order = parsed.order.filter((id): id is ColumnId => known.has(id as ColumnId));
        for (const def of COLUMN_DEFS) {
          if (!order.includes(def.id)) order.push(def.id);
        }
        this.columnOrder.set(order);
      }
      if (parsed.visible && typeof parsed.visible === 'object') {
        const visible = { ...this.columnVisible() };
        for (const def of COLUMN_DEFS) {
          const value = parsed.visible[def.id];
          if (typeof value === 'boolean') visible[def.id] = value;
        }
        this.columnVisible.set(visible);
      }
      if (typeof parsed.sortKey === 'string') this.sortKey.set(parsed.sortKey as SortKey);
      if (typeof parsed.sortAsc === 'boolean') this.sortAsc.set(parsed.sortAsc);
      if (parsed.filterMode === 'explore' || parsed.filterMode === 'all') {
        this.filterMode.set(parsed.filterMode);
      }
    } catch {
      // ignore corrupt layout
    }
  }

  private persistLayout(): void {
    const payload: GridLayout = {
      order: this.columnOrder(),
      visible: this.columnVisible(),
      sortKey: this.sortKey(),
      sortAsc: this.sortAsc(),
      filterMode: this.filterMode(),
    };
    try {
      globalThis.localStorage?.setItem(LAYOUT_STORAGE_KEY, JSON.stringify(payload));
    } catch {
      // ignore quota / private mode
    }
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
                  cmScore: res.cmScore ?? null,
                  applyCount: Number(res.applyCount) || 0,
                  jobDescription: res.jobDescription ?? null,
                  jobDescriptionCapturedAt: res.jobDescriptionCapturedAt ?? null,
                  resumeUsed: res.resumeUsed ?? null,
                  jobTitle: res.jobTitle ?? row.jobTitle,
                  location: res.location ?? row.location,
                  compMin: res.compMin ?? row.compMin ?? null,
                  compMax: res.compMax ?? row.compMax ?? null,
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
      case 'cmScore':
        return job.cmScore ?? 0;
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
