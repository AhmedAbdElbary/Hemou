import { HttpErrorResponse } from '@angular/common/http';

export interface PagedResult<T> {
  items: T[];
  totalCount: number;
  page: number;
  pageSize: number;
}

export interface DocumentSummary {
  id: string;
  source: string;
  externalId: string;
  title: string;
  fileName: string;
  extension: string;
  detectedMimeType: string;
  sizeBytes: number;
  level: string;
  status: string;
  documentType: string;
  isOutdated: boolean;
  createdAtUtc: string;
  updatedAtUtc: string;
}

export interface BoundingBoxDto {
  left: number;
  bottom: number;
  right: number;
  top: number;
  pageWidthPdfUnits: number;
  pageHeightPdfUnits: number;
}

export interface ExtractedFieldDto {
  id: string;
  fieldName: string;
  value: string;
  normalizedValue: string | null;
  confidence: number;
  method: string;
  page: number;
  pageWidthPdfUnits: number | null;
  pageHeightPdfUnits: number | null;
  bbox: BoundingBoxDto | null;
  isPersonalData: boolean;
  isHumanCorrected: boolean;
  correctedBy: string | null;
  correctedAtUtc: string | null;
  version: number;
  extractorVersion: string;
}

export interface RevisionHistoryEntryDto {
  documentId: string;
  title: string;
  fileName: string;
  revisionLabel: string | null;
  status: string;
  isCurrentRevision: boolean;
  createdAtUtc: string;
}

export interface DocumentChunkDto {
  id: string;
  ordinal: number;
  content: string;
  locatorJson: string;
  documentType: string;
  isCurrentRevision: boolean;
  tokenCount: number;
  createdAtUtc: string;
}

export interface DocumentDetail {
  id: string;
  source: string;
  externalId: string;
  title: string;
  fileName: string;
  extension: string;
  declaredMimeType: string;
  detectedMimeType: string;
  sizeBytes: number;
  contentHash: string;
  level: string;
  status: string;
  documentType: string;
  metadata: Record<string, string>;
  warnings: string[];
  parserName: string | null;
  parserVersion: string | null;
  classificationConfidence: number | null;
  classificationMethod: string | null;
  classifierVersion: string | null;
  extractorVersion: string | null;
  revisionGroupId: string | null;
  revisionLabel: string | null;
  isCurrentRevision: boolean;
  embeddingModel: string | null;
  indexProfile: string | null;
  isOutdated: boolean;
  errorMessage: string | null;
  createdAtUtc: string;
  updatedAtUtc: string;
  version: number;
  extractedFields: ExtractedFieldDto[];
  revisionHistory: RevisionHistoryEntryDto[];
}

export interface IngestionJobSummary {
  id: string;
  source: string;
  kind: string;
  status: string;
  discovered: number;
  processed: number;
  skipped: number;
  failed: number;
  deleted: number;
  embeddingCalls: number;
  requestedAtUtc: string;
  startedAtUtc: string | null;
  heartbeatAtUtc: string | null;
  completedAtUtc: string | null;
  errorMessage: string | null;
}

export interface ListDocumentsParams {
  page: number;
  pageSize: number;
  sortBy?: string;
  sortDirection?: 'asc' | 'desc';
  source?: string;
  status?: string;
  level?: string;
  search?: string;
  documentType?: string;
  revision?: 'current' | 'superseded' | 'all';
  metadataKey?: string;
  metadataValue?: string;
}

export interface ReviewItemDto {
  id: string;
  documentId: string;
  documentTitle: string;
  fileName: string;
  documentType: string;
  fieldName: string | null;
  reason: string;
  status: string;
  reviewer: string | null;
  decision: string | null;
  decisionNote: string | null;
  correctedValue: string | null;
  createdAtUtc: string;
  resolvedAtUtc: string | null;
}

export interface ListReviewItemsParams {
  page: number;
  pageSize: number;
  status?: string;
}

export type ReviewDecisionAction = 'Accept' | 'Correct' | 'Reject';

export interface SubmitReviewDecisionRequest {
  decision: ReviewDecisionAction;
  reviewer: string;
  correctedValue?: string | null;
  decisionNote?: string | null;
  fieldName?: string | null;
}

export interface StartIngestionJobRequest {
  source: string;
}

export interface StartIngestionJobResponse {
  id: string;
}

export interface ReprocessDocumentsRequest {
  source?: string | null;
  onlyOutdated: boolean;
}

export interface ReprocessDocumentsResponse {
  jobIds: string[];
}

export function mapKnowledgeHttpError(error: unknown): string {
  if (!(error instanceof HttpErrorResponse)) {
    return 'An unexpected error occurred.';
  }

  if (error.status === 404) {
    return 'Library endpoints are disabled or the item is not accessible';
  }

  if (error.status === 409) {
    return 'An ingestion job is already running for this source';
  }

  const problem = parseProblemDetails(error.error);
  if (problem) {
    return problem;
  }

  if (error.status === 0) {
    return 'Could not reach the Hemou API. Check that the backend is running.';
  }

  return `Request failed (HTTP ${error.status}).`;
}

function parseProblemDetails(body: unknown): string | null {
  if (typeof body === 'string') {
    try {
      body = JSON.parse(body);
    } catch {
      return null;
    }
  }

  if (typeof body !== 'object' || body === null) {
    return null;
  }

  const record = body as { detail?: unknown; title?: unknown };
  if (typeof record.detail === 'string' && record.detail.trim().length > 0) {
    return record.detail;
  }
  if (typeof record.title === 'string' && record.title.trim().length > 0) {
    return record.title;
  }

  return null;
}
