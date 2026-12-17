import { HttpClient, HttpParams } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { Observable } from 'rxjs';
import { environment } from '../../../environments/environment';
import {
  AdminAiProviderDto,
  AdminAiProviderTestConnectionResult,
  AdminDocumentTypeDto,
  AdminFormatDto,
  AdminIndexProfileDto,
  AdminIndexProfileProvidersRequest,
  AdminJobDto,
  AdminJobsQuery,
  AdminJobsResponse,
  AdminReprocessRequest,
  AdminReprocessResponse,
  AdminSettingsDto,
  AdminSourceDto,
  AdminSourceExternalEgressRequest,
  AdminTemplateDto,
  UpsertAdminAiProviderRequest,
  UpsertAdminDocumentTypeRequest,
  UpsertAdminFormatRequest,
  UpsertAdminIndexProfileRequest,
  UpsertAdminSourceRequest,
  UpsertAdminTemplateRequest,
} from './admin.models';

@Injectable({ providedIn: 'root' })
export class AdminApiService {
  private readonly http = inject(HttpClient);
  private readonly baseUrl = `${environment.apiBaseUrl}/api/admin`;

  listSources(): Observable<AdminSourceDto[]> {
    return this.http.get<AdminSourceDto[]>(`${this.baseUrl}/sources`);
  }

  upsertSource(name: string, request: UpsertAdminSourceRequest): Observable<AdminSourceDto> {
    return this.http.put<AdminSourceDto>(`${this.baseUrl}/sources/${encodeURIComponent(name)}`, request);
  }

  updateSourceExternalEgress(name: string, request: AdminSourceExternalEgressRequest): Observable<AdminSourceDto> {
    return this.http.put<AdminSourceDto>(`${this.baseUrl}/sources/${encodeURIComponent(name)}/external-egress`, request);
  }

  listJobs(query: AdminJobsQuery = {}): Observable<AdminJobsResponse> {
    let params = new HttpParams()
      .set('limit', String(query.limit ?? 50))
      .set('offset', String(query.offset ?? 0));
    if (query.status) {
      params = params.set('status', query.status);
    }
    if (query.source) {
      params = params.set('source', query.source);
    }
    return this.http.get<AdminJobsResponse>(`${this.baseUrl}/jobs`, { params });
  }

  retryJob(id: string): Observable<AdminJobDto> {
    return this.http.post<AdminJobDto>(`${this.baseUrl}/jobs/${encodeURIComponent(id)}/retry`, {});
  }

  listFormats(): Observable<AdminFormatDto[]> {
    return this.http.get<AdminFormatDto[]>(`${this.baseUrl}/formats`);
  }

  upsertFormat(name: string, request: UpsertAdminFormatRequest): Observable<AdminFormatDto> {
    return this.http.put<AdminFormatDto>(`${this.baseUrl}/formats/${encodeURIComponent(name)}`, request);
  }

  listDocumentTypes(): Observable<AdminDocumentTypeDto[]> {
    return this.http.get<AdminDocumentTypeDto[]>(`${this.baseUrl}/document-types`);
  }

  upsertDocumentType(name: string, request: UpsertAdminDocumentTypeRequest): Observable<AdminDocumentTypeDto> {
    return this.http.put<AdminDocumentTypeDto>(`${this.baseUrl}/document-types/${encodeURIComponent(name)}`, request);
  }

  listTemplates(): Observable<AdminTemplateDto[]> {
    return this.http.get<AdminTemplateDto[]>(`${this.baseUrl}/templates`);
  }

  upsertTemplate(id: string, request: UpsertAdminTemplateRequest): Observable<AdminTemplateDto> {
    return this.http.put<AdminTemplateDto>(`${this.baseUrl}/templates/${encodeURIComponent(id)}`, request);
  }

  listIndexProfiles(): Observable<AdminIndexProfileDto[]> {
    return this.http.get<AdminIndexProfileDto[]>(`${this.baseUrl}/index-profiles`);
  }

  upsertIndexProfile(name: string, request: UpsertAdminIndexProfileRequest): Observable<AdminIndexProfileDto> {
    return this.http.put<AdminIndexProfileDto>(`${this.baseUrl}/index-profiles/${encodeURIComponent(name)}`, request);
  }

  bindIndexProfileProviders(name: string, request: AdminIndexProfileProvidersRequest): Observable<AdminIndexProfileDto> {
    return this.http.put<AdminIndexProfileDto>(`${this.baseUrl}/index-profiles/${encodeURIComponent(name)}/providers`, request);
  }

  listAiProviders(): Observable<AdminAiProviderDto[]> {
    return this.http.get<AdminAiProviderDto[]>(`${this.baseUrl}/ai-providers`);
  }

  upsertAiProvider(id: string, request: UpsertAdminAiProviderRequest): Observable<AdminAiProviderDto> {
    return this.http.put<AdminAiProviderDto>(`${this.baseUrl}/ai-providers/${encodeURIComponent(id)}`, request);
  }

  testAiProviderConnection(id: string): Observable<AdminAiProviderTestConnectionResult> {
    return this.http.post<AdminAiProviderTestConnectionResult>(
      `${this.baseUrl}/ai-providers/${encodeURIComponent(id)}/test-connection`,
      {},
    );
  }

  getSettings(): Observable<AdminSettingsDto> {
    return this.http.get<AdminSettingsDto>(`${this.baseUrl}/settings`);
  }

  updateSettings(request: AdminSettingsDto): Observable<AdminSettingsDto> {
    return this.http.put<AdminSettingsDto>(`${this.baseUrl}/settings`, request);
  }

  reprocess(request: AdminReprocessRequest): Observable<AdminReprocessResponse> {
    return this.http.post<AdminReprocessResponse>(`${this.baseUrl}/reprocess`, request);
  }
}
