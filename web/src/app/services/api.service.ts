import { HttpClient, HttpHeaders } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { environment } from '../../environments/environment';
import {
  DeleteBatchResponse,
  DeleteJobResponse,
  IgnoreWithoutDescriptionResponse,
  ImportResponse,
  JobDto,
  JobsListResponse,
  JobUpdateRequest,
  ParseResponse,
} from '../models/job';

@Injectable({ providedIn: 'root' })
export class ApiService {
  private readonly http = inject(HttpClient);
  private readonly baseUrl = environment.apiBaseUrl.replace(/\/$/, '');

  parse(text: string): Observable<ParseResponse> {
    return this.http.post<ParseResponse>(
      `${this.baseUrl}/api/parse`,
      { text },
      { headers: this.headers() },
    );
  }

  importJobs(jobs: JobDto[]): Observable<ImportResponse> {
    return this.http.post<ImportResponse>(
      `${this.baseUrl}/api/jobs/import`,
      { jobs },
      { headers: this.headers() },
    );
  }

  listJobs(take = 500): Observable<JobsListResponse> {
    return this.http.get<JobsListResponse>(`${this.baseUrl}/api/jobs`, {
      headers: this.headers(),
      params: { take: String(take) },
    });
  }

  listJobsForRating(take = 500): Observable<JobsListResponse> {
    return this.http.get<JobsListResponse>(`${this.baseUrl}/api/jobs`, {
      headers: this.headers(),
      params: {
        take: String(take),
        unrated: 'true',
        hasDescription: 'true',
        fields: 'rating',
      },
    });
  }

  ignoreWithoutDescription(): Observable<IgnoreWithoutDescriptionResponse> {
    return this.http.post<IgnoreWithoutDescriptionResponse>(
      `${this.baseUrl}/api/jobs/ignore-without-description`,
      {},
      { headers: this.headers() },
    );
  }

  getJob(linkedInJobId: string): Observable<JobDto> {
    return this.http.get<JobDto>(`${this.baseUrl}/api/jobs/${encodeURIComponent(linkedInJobId)}`, {
      headers: this.headers(),
    });
  }

  updateJob(linkedInJobId: string, patch: JobUpdateRequest): Observable<JobDto> {
    return this.http.post<JobDto>(
      `${this.baseUrl}/api/jobs/${encodeURIComponent(linkedInJobId)}`,
      patch,
      { headers: this.headers() },
    );
  }

  deleteJob(linkedInJobId: string): Observable<DeleteJobResponse> {
    return this.http.delete<DeleteJobResponse>(
      `${this.baseUrl}/api/jobs/${encodeURIComponent(linkedInJobId)}`,
      { headers: this.headers() },
    );
  }

  deleteImportBatch(importBatchId: number): Observable<DeleteBatchResponse> {
    return this.http.delete<DeleteBatchResponse>(
      `${this.baseUrl}/api/jobs/batch/${importBatchId}`,
      { headers: this.headers() },
    );
  }

  private headers(): HttpHeaders {
    let headers = new HttpHeaders({ 'Content-Type': 'application/json' });
    if (environment.apiKey) {
      headers = headers.set('X-Api-Key', environment.apiKey);
    }
    return headers;
  }
}
