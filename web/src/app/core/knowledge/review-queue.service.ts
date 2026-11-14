import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { environment } from '../../../environments/environment';
import {
  ListReviewItemsParams,
  PagedResult,
  ReviewItemDto,
  SubmitReviewDecisionRequest,
} from './knowledge.models';

@Injectable({
  providedIn: 'root',
})
export class ReviewQueueService {
  private readonly http = inject(HttpClient);
  private readonly baseUrl = `${environment.apiBaseUrl}/api/review/items`;

  list(request: ListReviewItemsParams): Observable<PagedResult<ReviewItemDto>> {
    let params = new HttpParams()
      .set('page', request.page)
      .set('pageSize', request.pageSize);

    if (request.status) {
      params = params.set('status', request.status);
    }

    return this.http.get<PagedResult<ReviewItemDto>>(this.baseUrl, { params });
  }

  submitDecision(id: string, request: SubmitReviewDecisionRequest): Observable<ReviewItemDto> {
    const decisionCode = request.decision === 'Accept' ? 0 : request.decision === 'Correct' ? 1 : 2;
    return this.http.post<ReviewItemDto>(
      `${this.baseUrl}/${encodeURIComponent(id)}/decision`,
      {
        decision: decisionCode,
        reviewer: request.reviewer,
        correctedValue: request.correctedValue ?? null,
        decisionNote: request.decisionNote ?? null,
        fieldName: request.fieldName ?? null,
      },
    );
  }
}
