import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { environment } from '../../../environments/environment';
import {
  CodeRepositoryDto,
  CodeSnapshotDto,
  CodeSymbolDto,
  CodeSyncResultDto,
  SearchCodeSymbolsParams,
} from './code.models';

@Injectable({
  providedIn: 'root',
})
export class CodeApiService {
  private readonly http = inject(HttpClient);
  private readonly baseUrl = `${environment.apiBaseUrl}/api/code`;

  listRepositories(): Observable<CodeRepositoryDto[]> {
    return this.http.get<CodeRepositoryDto[]>(`${this.baseUrl}/repositories`);
  }

  syncRepository(name: string): Observable<CodeSyncResultDto> {
    return this.http.post<CodeSyncResultDto>(
      `${this.baseUrl}/repositories/${encodeURIComponent(name)}/sync`,
      {},
    );
  }

  searchSymbols(request: SearchCodeSymbolsParams = {}): Observable<CodeSymbolDto[]> {
    let params = new HttpParams();
    if (request.q) {
      params = params.set('q', request.q);
    }
    if (request.repo) {
      params = params.set('repo', request.repo);
    }
    if (request.language) {
      params = params.set('language', request.language);
    }
    if (request.kind) {
      params = params.set('kind', request.kind);
    }
    if (request.limit !== undefined) {
      params = params.set('limit', request.limit);
    }
    return this.http.get<CodeSymbolDto[]>(`${this.baseUrl}/symbols`, { params });
  }

  buildSnapshotUrl(repo: string, commit: string, relativePath: string): string {
    const encodedSegments = relativePath
      .split('/')
      .filter((segment) => segment.length > 0)
      .map((segment) => encodeURIComponent(segment));
    return `${this.baseUrl}/snapshots/${encodeURIComponent(repo)}/${encodeURIComponent(commit)}/${encodedSegments.join('/')}`;
  }

  getSnapshot(repo: string, commit: string, relativePath: string): Observable<CodeSnapshotDto> {
    return this.http.get<CodeSnapshotDto>(this.buildSnapshotUrl(repo, commit, relativePath));
  }
}
