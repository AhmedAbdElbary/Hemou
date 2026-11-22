import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { environment } from '../../../environments/environment';
import {
  ApprovalDecisionAction,
  ApprovalDetailDto,
  ApprovalSummaryDto,
  DecideApprovalOutcomeDto,
  WorkflowRunDto,
} from './approval.models';

@Injectable({
  providedIn: 'root',
})
export class ApprovalsService {
  private readonly http = inject(HttpClient);
  private readonly baseUrl = environment.apiBaseUrl;

  list(): Observable<ApprovalSummaryDto[]> {
    return this.http.get<ApprovalSummaryDto[]>(`${this.baseUrl}/api/approvals`);
  }

  getDetail(id: string): Observable<ApprovalDetailDto> {
    return this.http.get<ApprovalDetailDto>(`${this.baseUrl}/api/approvals/${encodeURIComponent(id)}`);
  }

  decide(
    id: string,
    action: ApprovalDecisionAction,
    editedArgsJson?: string | null,
    decisionNote?: string | null,
  ): Observable<DecideApprovalOutcomeDto> {
    const actionNumericMap: Record<ApprovalDecisionAction, number> = {
      Approve: 0,
      EditAndApprove: 1,
      Confirm: 2,
      Reject: 3,
    };

    return this.http.post<DecideApprovalOutcomeDto>(
      `${this.baseUrl}/api/approvals/${encodeURIComponent(id)}/decision`,
      {
        action: actionNumericMap[action],
        editedArgsJson: editedArgsJson ?? null,
        decisionNote: decisionNote ?? null,
      },
    );
  }

  reauthorize(id: string): Observable<DecideApprovalOutcomeDto> {
    return this.http.post<DecideApprovalOutcomeDto>(
      `${this.baseUrl}/api/approvals/${encodeURIComponent(id)}/reauthorize`,
      {},
    );
  }

  getWorkflowRun(id: string): Observable<WorkflowRunDto> {
    return this.http.get<WorkflowRunDto>(`${this.baseUrl}/api/workflows/${encodeURIComponent(id)}`);
  }
}
