import { HttpClient, HttpParams } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { Observable } from 'rxjs';
import { environment } from '../../../environments/environment';
import {
  CreateDataSubjectRequestPayload,
  DataSubjectRequestResponse,
} from './data-subject-requests.models';

@Injectable({ providedIn: 'root' })
export class DataSubjectRequestsService {
  private readonly http = inject(HttpClient);
  private readonly baseUrl = `${environment.apiBaseUrl}/api/privacy/data-subject-requests`;

  create(payload: CreateDataSubjectRequestPayload): Observable<DataSubjectRequestResponse> {
    return this.http.post<DataSubjectRequestResponse>(this.baseUrl, payload);
  }

  list(subjectId?: string | null): Observable<DataSubjectRequestResponse[]> {
    let params = new HttpParams();
    const trimmed = subjectId?.trim();
    if (trimmed) {
      params = params.set('subjectId', trimmed);
    }
    return this.http.get<DataSubjectRequestResponse[]>(this.baseUrl, { params });
  }

  getById(id: string): Observable<DataSubjectRequestResponse> {
    return this.http.get<DataSubjectRequestResponse>(`${this.baseUrl}/${encodeURIComponent(id)}`);
  }

  downloadExport(id: string): Observable<Blob> {
    return this.http.get(`${this.baseUrl}/${encodeURIComponent(id)}/export`, {
      responseType: 'blob',
    });
  }
}
