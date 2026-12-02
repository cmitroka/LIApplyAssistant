import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';

import { environment } from '../../environments/environment';
import { JobDto } from '../models/job';
import { ApiService } from './api.service';

describe('ApiService', () => {
  let service: ApiService;
  let http: HttpTestingController;
  const originalKey = environment.apiKey;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    service = TestBed.inject(ApiService);
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    environment.apiKey = originalKey;
    http.verify();
  });

  it('posts paste text to /api/parse without an API key by default', () => {
    service.parse('Senior Designer').subscribe();

    const req = http.expectOne('http://127.0.0.1:5088/api/parse');
    expect(req.request.method).toBe('POST');
    expect(req.request.body).toEqual({ text: 'Senior Designer' });
    expect(req.request.headers.get('Content-Type')).toBe('application/json');
    expect(req.request.headers.has('X-Api-Key')).toBeFalse();
    req.flush({ jobs: [], count: 0 });
  });

  it('sends X-Api-Key when the environment configures one', () => {
    environment.apiKey = 'dev-key';

    service.parse('card').subscribe();

    const req = http.expectOne('http://127.0.0.1:5088/api/parse');
    expect(req.request.headers.get('X-Api-Key')).toBe('dev-key');
    req.flush({ jobs: [], count: 0 });
  });

  it('posts selected jobs to /api/jobs/import', () => {
    const jobs: JobDto[] = [
      {
        jobTitle: 'Designer',
        company: 'Northstar',
        location: 'Downingtown, PA',
        viewed: false,
        applied: false,
        ignored: false,
        remote: false,
        applyCount: 0,
        isTopApplicant: false,
        postedDateText: '2026-01-01',
        compensationText: '100,000 - 120,000',
      },
    ];
    let added = -1;

    service.importJobs(jobs).subscribe((res) => {
      added = res.added;
    });

    const req = http.expectOne('http://127.0.0.1:5088/api/jobs/import');
    expect(req.request.body).toEqual({ jobs });
    req.flush({ added: 1, updated: 0, skipped: 0, total: 1, importBatchId: 3, errors: [] });
    expect(added).toBe(1);
  });

  it('deletes a job and an import batch', () => {
    service.deleteJob('ABC').subscribe();
    const one = http.expectOne('http://127.0.0.1:5088/api/jobs/ABC');
    expect(one.request.method).toBe('DELETE');
    one.flush({ deleted: true, linkedInJobId: 'ABC' });

    service.deleteImportBatch(9).subscribe();
    const batch = http.expectOne('http://127.0.0.1:5088/api/jobs/batch/9');
    expect(batch.request.method).toBe('DELETE');
    batch.flush({ deleted: 4, importBatchId: 9 });
  });

  it('lists saved jobs from /api/jobs', () => {
    let count = -1;
    service.listJobs(100).subscribe((res) => {
      count = res.count;
    });

    const req = http.expectOne('http://127.0.0.1:5088/api/jobs?take=100');
    expect(req.request.method).toBe('GET');
    req.flush({ jobs: [], count: 0 });
    expect(count).toBe(0);
  });

  it('posts optional job field updates to /api/jobs/{linkedInJobId}', () => {
    service.updateJob('ABC', { applied: true, rating: 8 }).subscribe();
    const appliedReq = http.expectOne('http://127.0.0.1:5088/api/jobs/ABC');
    expect(appliedReq.request.method).toBe('POST');
    expect(appliedReq.request.body).toEqual({ applied: true, rating: 8 });
    appliedReq.flush({
      linkedInJobId: 'ABC',
      applied: true,
      rating: 8,
      remote: false,
      ignored: false,
      applyCount: 0,
      viewed: false,
      isTopApplicant: false,
    });

    service.updateJob('A/B', { rating: null, remote: true, applyCount: 147 }).subscribe();
    const patchReq = http.expectOne('http://127.0.0.1:5088/api/jobs/A%2FB');
    expect(patchReq.request.body).toEqual({ rating: null, remote: true, applyCount: 147 });
    patchReq.flush({
      linkedInJobId: 'A/B',
      rating: null,
      remote: true,
      applyCount: 147,
      applied: false,
      ignored: false,
      viewed: false,
      isTopApplicant: false,
    });
  });
});

describe('ApiService base URL', () => {
  const originalBase = environment.apiBaseUrl;

  beforeEach(() => {
    environment.apiBaseUrl = 'http://127.0.0.1:5088/';
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
  });

  afterEach(() => {
    environment.apiBaseUrl = originalBase;
    TestBed.inject(HttpTestingController).verify();
  });

  it('strips a trailing slash before joining paths', () => {
    TestBed.inject(ApiService).importJobs([]).subscribe();

    const req = TestBed.inject(HttpTestingController).expectOne(
      'http://127.0.0.1:5088/api/jobs/import',
    );
    expect(req.request.body).toEqual({ jobs: [] });
    req.flush({ added: 0, updated: 0, skipped: 0, total: 0, errors: [] });
  });
});
