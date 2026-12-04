import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import {
  ComponentFixture,
  discardPeriodicTasks,
  fakeAsync,
  TestBed,
  tick,
} from '@angular/core/testing';

import { JobDto } from '../../models/job';
import { JobGridComponent } from './job-grid.component';

describe('JobGridComponent', () => {
  let fixture: ComponentFixture<JobGridComponent>;
  let component: JobGridComponent;
  let http: HttpTestingController;

  const sampleJobs: JobDto[] = [
    {
      linkedInJobId: 'JOB1',
      jobTitle: 'Director - AI-First Development',
      company: 'Las Vegas Sands Corp.',
      location: 'United States (Remote)',
      viewed: false,
      isTopApplicant: true,
      applyUrl: 'https://www.linkedin.com/jobs/view/4494672646/',
      postedDateText: '2 hours ago',
      compensationText: null,
      applied: false,
      ignored: false,
      remote: true,
      rating: null,
      cmScore: null,
      applyCount: 2,
      importBatchId: 1,
      createdAt: new Date(Date.now() - 90 * 60_000).toISOString(),
    },
    {
      linkedInJobId: 'JOB2',
      jobTitle: 'Applied Role',
      company: 'Acme',
      location: 'Remote',
      viewed: true,
      isTopApplicant: false,
      applyUrl: null,
      postedDateText: '1 day ago',
      compensationText: '$100K/yr',
      applied: true,
      appliedAt: '2026-11-20T12:00:00.000Z',
      ignored: false,
      remote: false,
      rating: 9,
      cmScore: 72,
      applyCount: 0,
      importBatchId: 2,
      createdAt: new Date(Date.now() - 3 * 24 * 60 * 60_000).toISOString(),
    },
    {
      linkedInJobId: 'JOB3',
      jobTitle: 'Ignored Role',
      company: 'Other Co',
      location: 'Austin, TX',
      viewed: false,
      isTopApplicant: false,
      applyUrl: 'https://www.linkedin.com/jobs/view/1/',
      postedDateText: null,
      compensationText: null,
      applied: false,
      ignored: true,
      ignoredAt: '2026-11-21T12:00:00.000Z',
      remote: false,
      rating: 3,
      cmScore: null,
      applyCount: 1,
      importBatchId: 1,
      createdAt: new Date(Date.now() - 30_000).toISOString(),
    },
  ];

  beforeEach(async () => {
    globalThis.localStorage?.removeItem('jobgrid.layout.v1');
    await TestBed.configureTestingModule({
      imports: [JobGridComponent],
      providers: [provideHttpClient(), provideHttpClientTesting()],
    }).compileComponents();

    fixture = TestBed.createComponent(JobGridComponent);
    component = fixture.componentInstance;
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    fixture.destroy();
    http.verify();
  });

  function flushJobs(jobs: JobDto[] = sampleJobs): void {
    fixture.detectChanges();
    const req = http.expectOne(
      (r) => r.url === 'http://127.0.0.1:5088/api/jobs' && r.method === 'GET',
    );
    req.flush({ jobs, count: jobs.length });
    fixture.detectChanges();
  }

  it('loads saved jobs and defaults to the All filter', () => {
    flushJobs();
    const element: HTMLElement = fixture.nativeElement;

    expect(element.querySelector('h1')?.textContent).toContain('Job Grid');
    expect(element.textContent).toContain('Review saved jobs');
    expect(element.textContent).toContain('1 to explore');
    expect(component.filterMode()).toBe('all');
    expect(component.sortKey()).toBe('rating');
    expect(component.sortAsc()).toBeFalse();
    expect(component.sortedJobs().map((j) => j.linkedInJobId)).toEqual(['JOB2', 'JOB3', 'JOB1']);
    expect(element.textContent).toContain('Director - AI-First Development');
    expect(element.textContent).toContain('Applied Role');
    expect(element.textContent).toContain('Ignored Role');
    const links = Array.from(element.querySelectorAll('.view-link')).map((a) =>
      a.getAttribute('href'),
    );
    expect(links).toContain('https://www.linkedin.com/jobs/view/4494672646/');
    expect(links).toContain('https://www.linkedin.com/jobs/view/1/');
  });

  it('shows an empty-database message when nothing is saved', () => {
    flushJobs([]);
    const element: HTMLElement = fixture.nativeElement;

    expect(element.textContent).toContain('Nothing in the database yet');
    expect(element.textContent).toContain('Paste & Parse');
  });

  it('shows a filter-empty message when explore has no remaining jobs', () => {
    flushJobs([sampleJobs[1], sampleJobs[2]]);
    component.setFilter('explore');
    fixture.detectChanges();
    const element: HTMLElement = fixture.nativeElement;

    expect(element.textContent).toContain('No jobs match this filter');
  });

  it('switches to To explore and back to All', () => {
    flushJobs();
    const buttons = Array.from(
      fixture.nativeElement.querySelectorAll('.toolbar .btn'),
    ) as HTMLButtonElement[];
    const allBtn = buttons.find((b) => b.textContent?.includes('All'));
    const exploreBtn = buttons.find((b) => b.textContent?.includes('To explore'));

    expect(component.filterMode()).toBe('all');
    expect(fixture.nativeElement.textContent).toContain('Applied Role');

    exploreBtn?.click();
    fixture.detectChanges();
    expect(component.filterMode()).toBe('explore');
    expect(fixture.nativeElement.textContent).not.toContain('Applied Role');

    allBtn?.click();
    fixture.detectChanges();
    expect(component.filterMode()).toBe('all');
    expect(fixture.nativeElement.textContent).toContain('Ignored Role');
  });

  it('sorts by job title when the header is clicked', () => {
    flushJobs();
    component.setFilter('all');
    fixture.detectChanges();

    const titleBtn = Array.from(
      fixture.nativeElement.querySelectorAll('.sort-btn') as NodeListOf<HTMLButtonElement>,
    ).find((b) => b.textContent?.includes('Job title'));
    expect(titleBtn).toBeTruthy();

    titleBtn!.click();
    fixture.detectChanges();
    expect(component.sortKey()).toBe('jobTitle');
    expect(component.sortAsc()).toBeTrue();
    expect(component.sortIndicator('jobTitle')).toContain('▲');

    titleBtn!.click();
    fixture.detectChanges();
    expect(component.sortAsc()).toBeFalse();
    expect(component.sortIndicator('jobTitle')).toContain('▼');
    expect(component.sortIndicator('company')).toBe('');
  });

  it('formats age labels from createdAt', () => {
    flushJobs();
    component.nowMs.set(Date.now());

    expect(component.ageLabel({ ...sampleJobs[0], createdAt: null })).toBe('—');
    expect(component.ageLabel({ ...sampleJobs[0], createdAt: 'not-a-date' })).toBe('—');
    expect(
      component.ageLabel({
        ...sampleJobs[0],
        createdAt: new Date(component.nowMs() - 30_000).toISOString(),
      }),
    ).toBe('just now');
    expect(
      component.ageLabel({
        ...sampleJobs[0],
        createdAt: new Date(component.nowMs() - 15 * 60_000).toISOString(),
      }),
    ).toBe('15m');
    expect(
      component.ageLabel({
        ...sampleJobs[0],
        createdAt: new Date(component.nowMs() - 3 * 60 * 60_000).toISOString(),
      }),
    ).toBe('3h');
    expect(
      component.ageLabel({
        ...sampleJobs[0],
        createdAt: new Date(component.nowMs() - (3 * 60 + 20) * 60_000).toISOString(),
      }),
    ).toBe('3h 20m');
    expect(
      component.ageLabel({
        ...sampleJobs[0],
        createdAt: new Date(component.nowMs() - 5 * 24 * 60 * 60_000).toISOString(),
      }),
    ).toBe('5d');
    expect(
      component.ageLabel({
        ...sampleJobs[0],
        createdAt: new Date(component.nowMs() - (5 * 24 + 2) * 60 * 60_000).toISOString(),
      }),
    ).toBe('5d 2h');
  });

  it('sorts across columns and toggles direction for the active key', () => {
    flushJobs();
    component.setFilter('all');
    fixture.detectChanges();

    component.sortBy('company');
    expect(component.sortKey()).toBe('company');
    expect(component.sortAsc()).toBeTrue();
    expect(component.sortedJobs().map((j) => j.company)).toEqual([
      'Acme',
      'Las Vegas Sands Corp.',
      'Other Co',
    ]);

    component.sortBy('location');
    expect(component.sortAsc()).toBeTrue();
    expect(component.sortedJobs()[0].location).toBe('Austin, TX');

    component.sortBy('viewed');
    expect(component.sortAsc()).toBeFalse();
    expect(component.sortedJobs()[0].viewed).toBeTrue();

    component.sortBy('isTopApplicant');
    expect(component.sortedJobs()[0].isTopApplicant).toBeTrue();

    component.sortBy('applied');
    expect(component.sortedJobs()[0].applied).toBeTrue();

    component.sortBy('ignored');
    expect(component.sortedJobs()[0].ignored).toBeTrue();

    component.sortBy('postedDateText');
    expect(component.sortedJobs().map((j) => j.postedDateText ?? '')).toEqual([
      '2 hours ago',
      '1 day ago',
      '',
    ]);

    component.sortBy('remote');
    expect(component.sortedJobs()[0].remote).toBeTrue();

    component.sortBy('rating');
    expect(component.sortedJobs()[0].rating).toBe(9);

    component.sortBy('appliedAt');
    expect(component.sortedJobs()[0].linkedInJobId).toBe('JOB2');

    component.sortBy('ignoredAt');
    expect(component.sortedJobs()[0].linkedInJobId).toBe('JOB3');

    component.sortBy('age');
    expect(component.sortAsc()).toBeFalse();
    expect(component.sortedJobs()[0].linkedInJobId).toBe('JOB3');

    component.sortBy('age');
    expect(component.sortAsc()).toBeTrue();
    expect(component.sortedJobs()[0].linkedInJobId).toBe('JOB2');

    // Unknown sort key hits the default branch and keeps a stable order by empty values.
    component.sortKey.set('unknown' as never);
    component.sortAsc.set(true);
    fixture.detectChanges();
    expect(
      component
        .sortedJobs()
        .map((j) => j.linkedInJobId)
        .sort(),
    ).toEqual(['JOB1', 'JOB2', 'JOB3']);

    // Invalid timestamps coerce to 0 in numeric sort columns.
    component.jobs.update((rows) =>
      rows.map((row) =>
        row.linkedInJobId === 'JOB2'
          ? { ...row, appliedAt: 'not-a-date', createdAt: 'also-bad' }
          : row,
      ),
    );
    component.sortBy('appliedAt');
    expect(component.sortedJobs().length).toBe(3);
    component.sortBy('age');
    expect(component.sortedJobs().length).toBe(3);
  });

  it('updates Applied for a row', () => {
    flushJobs();
    component.setFilter('all');
    fixture.detectChanges();

    const appliedJob = component.jobs().find((j) => j.linkedInJobId === 'JOB2')!;
    component.onAppliedChange(appliedJob, false);

    const req = http.expectOne('http://127.0.0.1:5088/api/jobs/JOB2');
    expect(req.request.method).toBe('POST');
    expect(req.request.body).toEqual({ applied: false });
    req.flush({
      ...appliedJob,
      applied: false,
      appliedAt: null,
    });
    fixture.detectChanges();

    expect(component.jobs().find((j) => j.linkedInJobId === 'JOB2')?.applied).toBeFalse();
  });

  it('updates Ignored for a row', () => {
    flushJobs();
    const exploreJob = component.jobs().find((j) => j.linkedInJobId === 'JOB1')!;
    component.onIgnoredChange(exploreJob, true);

    const req = http.expectOne('http://127.0.0.1:5088/api/jobs/JOB1');
    expect(req.request.body).toEqual({ ignored: true });
    req.flush({
      ...exploreJob,
      ignored: true,
      ignoredAt: '2026-11-26T12:00:00.000Z',
    });
    fixture.detectChanges();

    expect(component.jobs().find((j) => j.linkedInJobId === 'JOB1')?.ignored).toBeTrue();
    expect(component.exploreCount()).toBe(0);
  });

  it('shows Rating, CMScore, Apps, Batch, and checkbox columns and hides Compensation', () => {
    flushJobs();
    const element: HTMLElement = fixture.nativeElement;
    const headers = Array.from(element.querySelectorAll('th')).map((th) =>
      th.textContent?.replace(/\s+/g, ' ').trim(),
    );

    expect(headers.some((h) => h?.includes('Remote'))).toBeTrue();
    expect(headers.some((h) => h?.includes('Apps'))).toBeTrue();
    expect(headers.some((h) => h?.includes('Batch'))).toBeTrue();
    expect(headers.some((h) => h?.includes('Rating'))).toBeTrue();
    expect(headers.some((h) => h?.includes('CMScore'))).toBeTrue();
    expect(headers.some((h) => h?.includes('Resume'))).toBeTrue();
    expect(headers.some((h) => h?.includes('Applied'))).toBeTrue();
    expect(headers.some((h) => h?.includes('Ignore'))).toBeTrue();
    expect(headers.some((h) => h?.includes('Del'))).toBeTrue();
    expect(headers.some((h) => h?.includes('Compensation'))).toBeFalse();
    expect(element.querySelector('.rating-select')).not.toBeNull();
    expect(element.querySelector('.cmscore-input')).not.toBeNull();
    expect((element.querySelector('#cmscore-JOB2') as HTMLInputElement | null)?.value).toBe('72');
    const appsValues = Array.from(element.querySelectorAll('.col-apply-count')).map((td) =>
      td.textContent?.trim(),
    );
    expect(appsValues).toContain('2');
    expect(element.querySelector('input.apply-count-input')).toBeNull();
    expect(element.querySelector('.resume-label')).not.toBeNull();
    expect(element.querySelector('#remote-JOB1')).not.toBeNull();
    expect(element.querySelector('#applied-JOB1')).not.toBeNull();
    expect(element.querySelector('#ignore-JOB1')).not.toBeNull();
  });

  it('shows a 3-character read-only Resume label with full title', () => {
    flushJobs();
    component.jobs.update((rows) =>
      rows.map((row) =>
        row.linkedInJobId === 'JOB1' ? { ...row, resumeUsed: 'Chris_Mitroka_Resume.pdf' } : row,
      ),
    );
    fixture.detectChanges();

    const labels = Array.from(
      (fixture.nativeElement as HTMLElement).querySelectorAll('.resume-label'),
    ) as HTMLElement[];
    const labeled = labels.find((el) => el.getAttribute('title') === 'Chris_Mitroka_Resume.pdf');
    expect(labeled).not.toBeNull();
    expect(labeled!.textContent?.trim()).toBe('Chr');
  });

  it('renders Remote, Applied, and Ignore as checkboxes with saved state', () => {
    flushJobs();
    const element: HTMLElement = fixture.nativeElement;

    const remote = element.querySelector('#remote-JOB1') as HTMLInputElement | null;
    const applied = element.querySelector('#applied-JOB2') as HTMLInputElement | null;
    const ignored = element.querySelector('#ignore-JOB3') as HTMLInputElement | null;

    expect(remote?.type).toBe('checkbox');
    expect(remote?.checked).toBeTrue();
    expect(applied?.type).toBe('checkbox');
    expect(applied?.checked).toBeTrue();
    expect(ignored?.type).toBe('checkbox');
    expect(ignored?.checked).toBeTrue();
  });

  it('shows the saved rating in the dropdown', () => {
    flushJobs();

    const select = fixture.nativeElement.querySelector('#rating-JOB2') as HTMLSelectElement | null;
    expect(select).not.toBeNull();
    expect(select!.value).toBe('9');
  });

  it('updates Remote for a row', () => {
    flushJobs();
    const exploreJob = component.jobs().find((j) => j.linkedInJobId === 'JOB1')!;
    expect(exploreJob.remote).toBeTrue();
    component.setRemote(exploreJob, false);

    const req = http.expectOne('http://127.0.0.1:5088/api/jobs/JOB1');
    expect(req.request.body).toEqual({ remote: false });
    req.flush({ ...exploreJob, remote: false });
    fixture.detectChanges();

    expect(component.jobs().find((j) => j.linkedInJobId === 'JOB1')?.remote).toBeFalse();
  });

  it('updates Rating for a row', () => {
    flushJobs();
    const exploreJob = component.jobs().find((j) => j.linkedInJobId === 'JOB1')!;
    component.setRating(exploreJob, '7');

    const req = http.expectOne('http://127.0.0.1:5088/api/jobs/JOB1');
    expect(req.request.body).toEqual({ rating: 7 });
    req.flush({ ...exploreJob, rating: 7 });
    fixture.detectChanges();

    expect(component.jobs().find((j) => j.linkedInJobId === 'JOB1')?.rating).toBe(7);
  });

  it('updates CMScore for a row', () => {
    flushJobs();
    const exploreJob = component.jobs().find((j) => j.linkedInJobId === 'JOB1')!;
    component.setCMScore(exploreJob, '88');

    const req = http.expectOne('http://127.0.0.1:5088/api/jobs/JOB1');
    expect(req.request.body).toEqual({ cmScore: 88 });
    req.flush({ ...exploreJob, cmScore: 88 });
    fixture.detectChanges();

    expect(component.jobs().find((j) => j.linkedInJobId === 'JOB1')?.cmScore).toBe(88);
  });

  it('ignores out-of-range CMScore values', () => {
    flushJobs();
    const exploreJob = component.jobs().find((j) => j.linkedInJobId === 'JOB1')!;
    component.setCMScore(exploreJob, '0');
    component.setCMScore(exploreJob, '101');
    component.setCMScore(exploreJob, '12.5');
    http.expectNone(() => true);
    expect(component.jobs().find((j) => j.linkedInJobId === 'JOB1')?.cmScore ?? null).toBeNull();
  });

  it('deletes a single job after confirm', () => {
    flushJobs();
    spyOn(globalThis, 'confirm').and.returnValue(true);
    const exploreJob = component.jobs().find((j) => j.linkedInJobId === 'JOB1')!;
    component.deleteJob(exploreJob);

    const req = http.expectOne('http://127.0.0.1:5088/api/jobs/JOB1');
    expect(req.request.method).toBe('DELETE');
    req.flush({ deleted: true, linkedInJobId: 'JOB1' });
    fixture.detectChanges();

    expect(component.jobs().some((j) => j.linkedInJobId === 'JOB1')).toBeFalse();
  });

  it('deletes an import batch after confirm', () => {
    flushJobs();
    spyOn(globalThis, 'confirm').and.returnValue(true);
    component.deleteBatch(1);

    const req = http.expectOne('http://127.0.0.1:5088/api/jobs/batch/1');
    expect(req.request.method).toBe('DELETE');
    req.flush({ deleted: 2, importBatchId: 1 });
    fixture.detectChanges();

    expect(component.jobs().map((j) => j.linkedInJobId)).toEqual(['JOB2']);
  });

  it('surfaces load errors from the API', () => {
    fixture.detectChanges();
    const req = http.expectOne('http://127.0.0.1:5088/api/jobs?take=500');
    req.flush({ error: 'db locked' }, { status: 500, statusText: 'Server Error' });
    fixture.detectChanges();

    expect(component.error()).toBe('db locked');
    expect(fixture.nativeElement.querySelector('[role="alert"]')).not.toBeNull();
  });

  it('surfaces plain-string load errors from the API', () => {
    fixture.detectChanges();
    const req = http.expectOne('http://127.0.0.1:5088/api/jobs?take=500');
    req.flush('upstream down', { status: 500, statusText: 'Server Error' });
    fixture.detectChanges();

    expect(component.error()).toBe('upstream down');
  });

  it('surfaces Applied update errors from the API', () => {
    flushJobs();
    component.onAppliedChange(component.jobs()[0], true);

    const req = http.expectOne('http://127.0.0.1:5088/api/jobs/JOB1');
    req.flush({ error: 'not found' }, { status: 404, statusText: 'Not Found' });
    fixture.detectChanges();

    expect(component.error()).toBe('not found');
    expect(component.togglingKey()).toBeNull();
  });

  it('surfaces Ignored update errors and clears the in-flight key', () => {
    flushJobs();
    component.onIgnoredChange(component.jobs()[0], true);

    const req = http.expectOne('http://127.0.0.1:5088/api/jobs/JOB1');
    req.flush({ error: 'busy' }, { status: 500, statusText: 'Server Error' });
    fixture.detectChanges();

    expect(component.error()).toBe('busy');
    expect(component.togglingKey()).toBeNull();
  });

  it('resolves error copy from body, message, or fallback', () => {
    const errorMessage = (
      component as unknown as {
        errorMessage: (err: unknown, fallback: string) => string;
      }
    ).errorMessage.bind(component);

    expect(errorMessage({ error: ' plain ' }, 'fallback')).toBe(' plain ');
    expect(errorMessage({ error: { error: 'nested' } }, 'fallback')).toBe('nested');
    expect(errorMessage({ error: '   ' }, 'fallback')).toBe('fallback');
    expect(errorMessage({ error: null, message: 'transport failed' }, 'fallback')).toBe(
      'transport failed',
    );
    expect(errorMessage({ message: '' }, 'fallback')).toBe('fallback');
    expect(errorMessage(null, 'fallback')).toBe('fallback');
    expect(errorMessage('nope', 'fallback')).toBe('fallback');
  });

  it('treats a null jobs payload as an empty list', () => {
    fixture.detectChanges();
    const req = http.expectOne(
      (r) => r.url === 'http://127.0.0.1:5088/api/jobs' && r.method === 'GET',
    );
    req.flush({ jobs: null, count: 0 });
    fixture.detectChanges();

    expect(component.jobs()).toEqual([]);
    expect(fixture.nativeElement.textContent).toContain('Nothing in the database yet');
  });

  it('ignores updates without a job key or while another update is in flight', () => {
    flushJobs();
    component.onAppliedChange({ ...sampleJobs[0], linkedInJobId: '   ' }, true);
    component.onIgnoredChange({ ...sampleJobs[0], linkedInJobId: '' }, true);
    http.expectNone(() => true);

    component.togglingKey.set('BUSY');
    component.onIgnoredChange(sampleJobs[0], true);
    component.onAppliedChange(sampleJobs[0], true);
    http.expectNone(() => true);

    expect(component.togglingKey()).toBe('BUSY');
  });

  it('reloads jobs from the refresh button', () => {
    flushJobs();
    const refresh = Array.from(
      fixture.nativeElement.querySelectorAll('button') as NodeListOf<HTMLButtonElement>,
    ).find((b) => b.textContent?.includes('Refresh'));
    expect(refresh).toBeTruthy();

    refresh!.click();
    fixture.detectChanges();
    expect(component.loading()).toBeTrue();

    const req = http.expectOne('http://127.0.0.1:5088/api/jobs?take=500');
    req.flush({ jobs: [sampleJobs[0]], count: 1 });
    fixture.detectChanges();
    expect(component.jobs().length).toBe(1);
  });

  it('shows the description icon after sync finds a newly saved JD', fakeAsync(() => {
    flushJobs();
    expect(fixture.nativeElement.querySelector('.desc-link')).toBeNull();
    expect(component.loading()).toBeFalse();

    tick(2000);
    const req = http.expectOne('http://127.0.0.1:5088/api/jobs?take=500');
    expect(component.loading()).toBeFalse();
    // Fill every non-ignored row so the poll stops (no follow-up sync request).
    const withDescriptions = sampleJobs.map((j) =>
      j.ignored ? j : { ...j, jobDescription: 'Build things.\nShip often.' },
    );
    req.flush({ jobs: withDescriptions, count: withDescriptions.length });
    fixture.detectChanges();

    expect(
      component.hasDescription(component.jobs().find((j) => j.linkedInJobId === 'JOB1')!),
    ).toBeTrue();
    expect(fixture.nativeElement.querySelector('.desc-link')).toBeTruthy();
    discardPeriodicTasks();
  }));
});
