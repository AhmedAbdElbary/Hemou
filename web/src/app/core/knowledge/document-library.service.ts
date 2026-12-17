import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { environment } from '../../../environments/environment';
import {
  DocumentChunkDto,
  DocumentDetail,
  DocumentSummary,
  ListDocumentsParams,
  PagedResult,
} from './knowledge.models';

@Injectable({
  providedIn: 'root',
})
export class DocumentLibraryService {
  private readonly http = inject(HttpClient);
  private readonly baseUrl = `${environment.apiBaseUrl}/api/knowledge/documents`;

  list(request: ListDocumentsParams): Observable<PagedResult<DocumentSummary>> {
    let params = new HttpParams()
      .set('page', request.page)
      .set('pageSize', request.pageSize);

    if (request.sortBy) {
      params = params.set('sortBy', request.sortBy);
    }
    if (request.sortDirection) {
      params = params.set('sortDirection', request.sortDirection);
    }
    if (request.source) {
      params = params.set('source', request.source);
    }
    if (request.status) {
      params = params.set('status', request.status);
    }
    if (request.level) {
      params = params.set('level', request.level);
    }
    if (request.search) {
      params = params.set('search', request.search);
    }
    if (request.documentType) {
      params = params.set('documentType', request.documentType);
    }
    if (request.revision) {
      params = params.set('revision', request.revision);
    }
    if (request.metadataKey && request.metadataValue) {
      params = params.set('metadataKey', request.metadataKey);
      params = params.set('metadataValue', request.metadataValue);
    }

    return this.http.get<PagedResult<DocumentSummary>>(this.baseUrl, { params });
  }

  getDetail(id: string): Observable<DocumentDetail> {
    return this.http.get<DocumentDetail>(`${this.baseUrl}/${encodeURIComponent(id)}`);
  }

  getChunks(id: string): Observable<DocumentChunkDto[]> {
    return this.http.get<DocumentChunkDto[]>(`${this.baseUrl}/${encodeURIComponent(id)}/chunks`);
  }

  getInlinePdfUrl(id: string): string {
    return `${this.baseUrl}/${encodeURIComponent(id)}/download?inline=true`;
  }

  download(id: string): Observable<Blob> {
    return this.http.get(`${this.baseUrl}/${encodeURIComponent(id)}/download`, {
      responseType: 'blob',
    });
  }
}
