import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { environment } from '../../../environments/environment';
import {
  IngestionJobSummary,
  PagedResult,
  ReprocessDocumentsRequest,
  ReprocessDocumentsResponse,
  StartIngestionJobRequest,
  StartIngestionJobResponse,
} from './knowledge.models';

@Injectable({
  providedIn: 'root',
})
export class IngestionJobsService {
  private readonly http = inject(HttpClient);
  private readonly jobsUrl = `${environment.apiBaseUrl}/api/ingestion/jobs`;
  private readonly reprocessUrl = `${environment.apiBaseUrl}/api/knowledge/documents/reprocess`;

  list(page: number, pageSize: number, source?: string): Observable<PagedResult<IngestionJobSummary>> {
    let params = new HttpParams()
      .set('page', page)
      .set('pageSize', pageSize);

    if (source) {
      params = params.set('source', source);
    }

    return this.http.get<PagedResult<IngestionJobSummary>>(this.jobsUrl, { params });
  }

  get(id: string): Observable<IngestionJobSummary> {
    return this.http.get<IngestionJobSummary>(`${this.jobsUrl}/${encodeURIComponent(id)}`);
  }

  start(request: StartIngestionJobRequest): Observable<StartIngestionJobResponse> {
    return this.http.post<StartIngestionJobResponse>(this.jobsUrl, request);
  }

  reprocess(request: ReprocessDocumentsRequest): Observable<ReprocessDocumentsResponse> {
    return this.http.post<ReprocessDocumentsResponse>(this.reprocessUrl, request);
  }
}
