export type ApprovalDecisionAction = 'Approve' | 'EditAndApprove' | 'Confirm' | 'Reject';

export interface ApprovalSummaryDto {
  id: string;
  workflowRunId: string;
  toolName: string;
  targetResource: string;
  targetVersionETag?: string | null;
  status: string;
  requesterPrincipal: string;
  approverPrincipal?: string | null;
  executorPrincipal?: string | null;
  expiresAtUtc: string;
  createdAtUtc: string;
  decidedAtUtc?: string | null;
  executedAtUtc?: string | null;
  rowVersion: number;
  separationOfDutiesEnforced: boolean;
}

export interface ApprovalDetailDto {
  id: string;
  workflowRunId: string;
  toolName: string;
  targetResource: string;
  targetVersionETag?: string | null;
  beforeStateJson: string;
  afterStateJson: string;
  finalValidatedArgsJson: string;
  editedArgsJson?: string | null;
  involvedDocumentIds: string[];
  status: string;
  requesterPrincipal: string;
  approverPrincipal?: string | null;
  executorPrincipal?: string | null;
  idempotencyKey: string;
  payloadHash: string;
  executionIntentRecordedAtUtc?: string | null;
  expiresAtUtc: string;
  createdAtUtc: string;
  decidedAtUtc?: string | null;
  executedAtUtc?: string | null;
  decisionNote?: string | null;
  rowVersion: number;
  separationOfDutiesEnforced: boolean;
}

export interface DecideApprovalOutcomeDto {
  approval: ApprovalDetailDto;
  executionResponseJson?: string | null;
  reconfirmationRequired: boolean;
  reauthorizationRequired: boolean;
}

export interface WorkflowStepDto {
  id: string;
  ordinal: number;
  stepName: string;
  status: string;
  summaryJson: string;
  createdAtUtc: string;
}

export interface WorkflowRunDto {
  id: string;
  conversationId: string;
  requesterPrincipal: string;
  involvedDocumentIds: string[];
  status: string;
  steps: WorkflowStepDto[];
  createdAtUtc: string;
  updatedAtUtc: string;
}

export interface ApprovalStatusChangedEvent {
  eventId: string;
  approvalId: string;
  workflowRunId: string;
  toolName: string;
  targetResource: string;
  status: string;
  requesterPrincipal: string;
  involvedDocumentIds: string[];
  occurredAtUtc: string;
}
