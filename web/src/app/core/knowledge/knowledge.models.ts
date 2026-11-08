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
  extractorVersion: string | null;
  embeddingModel: string | null;
  indexProfile: string | null;
  isOutdated: boolean;
  errorMessage: string | null;
  createdAtUtc: string;
  updatedAtUtc: string;
  version: number;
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
