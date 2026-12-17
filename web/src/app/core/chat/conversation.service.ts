import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { environment } from '../../../environments/environment';
import { CitationEventDto } from './chat-stream-event';

export interface ConversationSummaryDto {
  id: string;
  title: string;
  createdAtUtc: string;
  updatedAtUtc: string;
}

export interface ConversationMessageDto {
  id: string;
  role: 'user' | 'assistant';
  content: string;
  createdAtUtc: string;
  citations: CitationEventDto[];
}

export interface ConversationDetailDto {
  id: string;
  title: string;
  createdAtUtc: string;
  updatedAtUtc: string;
  messages: ConversationMessageDto[];
}

export interface DocumentPreviewDto {
  id: string;
  title: string;
  fileName: string;
  contentType: string;
  previewKind: 'pdf' | 'markdown' | 'text';
  textContent: string | null;
  supportsPdfRegionViewer: boolean;
}

@Injectable({
  providedIn: 'root',
})
export class ConversationService {
  private readonly http = inject(HttpClient);
  private readonly baseUrl = environment.apiBaseUrl;

  list(): Observable<ConversationSummaryDto[]> {
    return this.http.get<ConversationSummaryDto[]>(`${this.baseUrl}/api/chat/conversations`);
  }

  get(id: string): Observable<ConversationDetailDto> {
    return this.http.get<ConversationDetailDto>(`${this.baseUrl}/api/chat/conversations/${id}`);
  }

  rename(id: string, title: string): Observable<void> {
    return this.http.patch<void>(`${this.baseUrl}/api/chat/conversations/${id}`, { title });
  }

  delete(id: string): Observable<void> {
    return this.http.delete<void>(`${this.baseUrl}/api/chat/conversations/${id}`);
  }

  getDocumentPreview(documentId: string): Observable<DocumentPreviewDto> {
    return this.http.get<DocumentPreviewDto>(`${this.baseUrl}/api/knowledge/documents/${documentId}/preview`);
  }

  getDownloadUrl(documentId: string, inline = false): string {
    return `${this.baseUrl}/api/knowledge/documents/${documentId}/download${inline ? '?inline=true' : ''}`;
  }
}
