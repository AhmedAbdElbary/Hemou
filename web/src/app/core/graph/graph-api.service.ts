import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { environment } from '../../../environments/environment';
import {
  GraphDirection,
  GraphEdgeEvidenceDto,
  GraphImpactResultDto,
  GraphLimitsDto,
  GraphNodeSummaryDto,
} from './graph.models';

@Injectable({
  providedIn: 'root',
})
export class GraphApiService {
  private readonly http = inject(HttpClient);
  private readonly baseUrl = `${environment.apiBaseUrl}/api/graph`;

  getLimits(): Observable<GraphLimitsDto> {
    return this.http.get<GraphLimitsDto>(`${this.baseUrl}/limits`);
  }

  searchNodes(q: string, limit?: number): Observable<GraphNodeSummaryDto[]> {
    let params = new HttpParams().set('q', q);
    if (limit !== undefined) {
      params = params.set('limit', limit);
    }
    return this.http.get<GraphNodeSummaryDto[]>(`${this.baseUrl}/nodes`, { params });
  }

  getImpact(nodeId: string, direction: GraphDirection, depth: number): Observable<GraphImpactResultDto> {
    const params = new HttpParams().set('direction', direction).set('depth', depth);
    return this.http.get<GraphImpactResultDto>(`${this.baseUrl}/nodes/${encodeURIComponent(nodeId)}/impact`, { params });
  }

  getEdgeEvidence(edgeId: string): Observable<GraphEdgeEvidenceDto> {
    return this.http.get<GraphEdgeEvidenceDto>(`${this.baseUrl}/edges/${encodeURIComponent(edgeId)}/evidence`);
  }
}
