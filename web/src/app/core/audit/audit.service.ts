import { HttpClient, HttpParams } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { Observable } from 'rxjs';
import { environment } from '../../../environments/environment';

export interface AuditEntryDto {
  sequenceNumber: number;
  id: string;
  occurredAtUtc: string;
  actorPrincipal: string;
  actionType: string;
  correlationId: string;
  resourceId: string;
  payloadDigest: string;
  prevHash: string;
  entryHash: string;
  chainVersion: number;
  payloadJson?: string | null;
}

export interface AuditVerificationDto {
  status: 'Valid' | 'ValidPayloadExpired' | 'Broken';
  message: string;
  checkedEntries: number;
  missingPayloads: number;
  brokenAtSequence?: number | null;
}

export interface AuditQueryFilter {
  actor?: string;
  from?: string;
  to?: string;
  tool?: string;
  actionType?: string;
  limit?: number;
}

@Injectable({ providedIn: 'root' })
export class AuditService {
  private readonly http = inject(HttpClient);
  private readonly baseUrl = `${environment.apiBaseUrl}/api/audit`;

  list(filter: AuditQueryFilter = {}): Observable<AuditEntryDto[]> {
    return this.http.get<AuditEntryDto[]>(this.baseUrl, { params: this.buildParams(filter) });
  }

  verify(): Observable<AuditVerificationDto> {
    return this.http.get<AuditVerificationDto>(`${this.baseUrl}/verify`);
  }

  export(format: 'csv' | 'json', filter: AuditQueryFilter = {}): Observable<Blob> {
    const params = this.buildParams(filter).set('format', format);
    return this.http.get(`${this.baseUrl}/export`, { params, responseType: 'blob' });
  }

  private buildParams(filter: AuditQueryFilter): HttpParams {
    let params = new HttpParams();
    if (filter.actor) params = params.set('actor', filter.actor);
    if (filter.from) params = params.set('from', filter.from);
    if (filter.to) params = params.set('to', filter.to);
    if (filter.tool) params = params.set('tool', filter.tool);
    if (filter.actionType) params = params.set('actionType', filter.actionType);
    if (filter.limit) params = params.set('limit', String(filter.limit));
    return params;
  }
}
