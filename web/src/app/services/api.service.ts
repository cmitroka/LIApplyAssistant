import { HttpClient, HttpHeaders } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { environment } from '../../environments/environment';
import {
  AppliedToggleResponse,
  IgnoredToggleResponse,
  ImportResponse,
  JobDto,
  JobsListResponse,
  ParseResponse,
  RatingResponse,
  RemoteResponse,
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

  toggleApplied(jobKey: string): Observable<AppliedToggleResponse> {
    return this.http.post<AppliedToggleResponse>(
      `${this.baseUrl}/api/jobs/${encodeURIComponent(jobKey)}/applied/toggle`,
      {},
      { headers: this.headers() },
    );
  }

  toggleIgnored(jobKey: string): Observable<IgnoredToggleResponse> {
    return this.http.post<IgnoredToggleResponse>(
      `${this.baseUrl}/api/jobs/${encodeURIComponent(jobKey)}/ignored/toggle`,
      {},
      { headers: this.headers() },
    );
  }

  setRating(jobKey: string, rating: number | null): Observable<RatingResponse> {
    return this.http.post<RatingResponse>(
      `${this.baseUrl}/api/jobs/${encodeURIComponent(jobKey)}/rating`,
      { rating },
      { headers: this.headers() },
    );
  }

  setRemote(jobKey: string, remote: boolean): Observable<RemoteResponse> {
    return this.http.post<RemoteResponse>(
      `${this.baseUrl}/api/jobs/${encodeURIComponent(jobKey)}/remote`,
      { remote },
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
