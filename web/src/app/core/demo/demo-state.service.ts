import { Injectable } from '@angular/core';
import {
  AdminAiProviderTestConnectionResult,
  AdminDocumentTypeDto,
  AdminFormatDto,
  AdminIndexProfileDto,
  AdminIndexProfileProvidersRequest,
  AdminJobDto,
  AdminSettingsDto,
  AdminSourceDto,
  AdminSourceExternalEgressRequest,
  AdminTemplateDto,
  UpsertAdminAiProviderRequest,
  UpsertAdminDocumentTypeRequest,
  UpsertAdminFormatRequest,
  UpsertAdminIndexProfileRequest,
  UpsertAdminSourceRequest,
  UpsertAdminTemplateRequest,
} from '../../features/admin/admin.models';
import {
  CreateDataSubjectRequestPayload,
  DataSubjectRequestResponse,
} from '../../features/privacy/data-subject-requests.models';
import {
  ApprovalDetailDto,
  ApprovalStatusChangedEvent,
  ApprovalSummaryDto,
  DecideApprovalOutcomeDto,
  WorkflowRunDto,
} from '../approvals/approval.models';
import { AuditEntryDto, AuditVerificationDto } from '../audit/audit.service';
import { ChatStreamEvent, CitationEventDto } from '../chat/chat-stream-event';
import { ChatFilterOptions, normalizeScopes } from '../chat/chat-stream.service';
import { ConversationDetailDto, ConversationSummaryDto, DocumentPreviewDto } from '../chat/conversation.service';
import { CodeRepositoryDto, CodeSnapshotDto, CodeSymbolDto, CodeSyncResultDto } from '../code/code.models';
import { ApiContractDetailDto, ApiContractPageDto, ApiContractSummaryDto } from '../contracts/contracts.models';
import { EvalComparisonDto, EvalRunSummaryDto } from '../evaluation/evaluation.service';
import {
  GraphDirection,
  GraphEdgeDto,
  GraphEdgeEvidenceDto,
  GraphImpactResultDto,
  GraphLimitsDto,
  GraphNodeDto,
  GraphNodeSummaryDto,
} from '../graph/graph.models';
import {
  DocumentChunkDto,
  DocumentDetail,
  DocumentSummary,
  IngestionJobSummary,
  PagedResult,
  ReviewItemDto,
} from '../knowledge/knowledge.models';
import {
  createDemoAdminData,
  createDemoApprovals,
  createDemoAuditEntries,
  createDemoCodeData,
  createDemoContracts,
  createDemoConversations,
  createDemoDocumentChunks,
  createDemoDocumentPreviews,
  createDemoDocuments,
  createDemoDsrs,
  createDemoEvalRuns,
  createDemoGraphData,
  createDemoJobs,
  createDemoReviewItems,
  createDemoWorkflows,
  DEMO_DEFAULT_GRAPH_NODE_ID,
  DEMO_USER,
} from './demo-data';

@Injectable({
  providedIn: 'root',
})
export class DemoStateService {
  private readonly documents: DocumentDetail[] = createDemoDocuments();
  private readonly previews: Record<string, DocumentPreviewDto> = createDemoDocumentPreviews();
  private readonly chunks: Record<string, DocumentChunkDto[]> = createDemoDocumentChunks();
  private readonly conversations: ConversationDetailDto[] = createDemoConversations();
  private readonly approvals: ApprovalDetailDto[] = createDemoApprovals();
  private readonly workflows: Record<string, WorkflowRunDto> = createDemoWorkflows();
  private readonly graph = createDemoGraphData();
  private readonly contracts: ApiContractDetailDto[] = createDemoContracts();
  private readonly code = createDemoCodeData();
  private readonly reviewItems: ReviewItemDto[] = createDemoReviewItems();
  private readonly jobs: IngestionJobSummary[] = createDemoJobs();
  private readonly auditEntries: AuditEntryDto[] = createDemoAuditEntries();
  private readonly evalRuns: EvalRunSummaryDto[] = createDemoEvalRuns();
  private readonly dsrs: DataSubjectRequestResponse[] = createDemoDsrs();
  private readonly admin = createDemoAdminData();
  private readonly uploadedBlobs = new Map<string, Blob>();
  private readonly uploadedBytes = new Map<string, Uint8Array<ArrayBuffer>>();
  private readonly jobRetries = new Map<string, number>();
  private readonly dsrExports = new Map<string, string>();
  private readonly reviewCorrectionFields = new Map<string, string>();

  private readonly approvalListeners = new Set<(evt: ApprovalStatusChangedEvent) => void>();
  private nextId = 1000;

  subscribeApprovalEvents(listener: (evt: ApprovalStatusChangedEvent) => void): () => void {
    this.approvalListeners.add(listener);
    return () => this.approvalListeners.delete(listener);
  }

  // --- Chat & Conversations ---

  listConversations(): ConversationSummaryDto[] {
    return this.conversations
      .map((c) => ({
        id: c.id,
        title: c.title,
        createdAtUtc: c.createdAtUtc,
        updatedAtUtc: c.updatedAtUtc,
      }))
      .sort((a, b) => b.updatedAtUtc.localeCompare(a.updatedAtUtc));
  }

  getConversation(id: string): ConversationDetailDto | null {
    return this.conversations.find((c) => c.id === id) ?? null;
  }

  renameConversation(id: string, title: string): boolean {
    const conv = this.conversations.find((c) => c.id === id);
    if (!conv) return false;
    conv.title = title.trim() || conv.title;
    conv.updatedAtUtc = new Date().toISOString();
    return true;
  }

  deleteConversation(id: string): boolean {
    const idx = this.conversations.findIndex((c) => c.id === id);
    if (idx < 0) return false;
    this.conversations.splice(idx, 1);
    return true;
  }

  async *streamChat(
    conversationId: string,
    message: string,
    signal?: AbortSignal,
    filter?: ChatFilterOptions,
  ): AsyncIterable<ChatStreamEvent> {
    const throwIfAborted = () => {
      if (signal?.aborted) {
        throw new DOMException('Aborted', 'AbortError');
      }
    };
    throwIfAborted();

    const now = new Date().toISOString();
    let conv = conversationId ? this.conversations.find((c) => c.id === conversationId) : undefined;
    if (!conv) {
      const id = `conv-demo-${++this.nextId}`;
      conv = {
        id,
        title: message.trim().slice(0, 48) || 'Demo Conversation',
        createdAtUtc: now,
        updatedAtUtc: now,
        messages: [],
      };
      this.conversations.unshift(conv);
    }

    conv.messages.push({
      id: `msg-u-${++this.nextId}`,
      role: 'user',
      content: message,
      createdAtUtc: now,
      citations: [],
    });
    conv.updatedAtUtc = now;

    const reply = this.buildDemoChatReply(conv.id, message, filter);

    for (const toolCall of reply.toolCalls) {
      throwIfAborted();
      yield { type: 'tool_call', conversationId: conv.id, toolCall };
      await this.delay(40, signal);
    }

    const words = reply.text.split(/(\s+)/);
    for (let i = 0; i < words.length; i += 4) {
      throwIfAborted();
      yield {
        type: 'delta',
        conversationId: conv.id,
        content: words.slice(i, i + 4).join(''),
      };
      await this.delay(18, signal);
    }

    for (const citation of reply.citations) {
      throwIfAborted();
      yield { type: 'citation', conversationId: conv.id, citation };
    }

    throwIfAborted();
    if (reply.approvalRequired) {
      yield {
        type: 'approval_required',
        conversationId: conv.id,
        approvalRequired: reply.approvalRequired,
      };
    }

    throwIfAborted();
    conv.messages.push({
      id: `msg-a-${++this.nextId}`,
      role: 'assistant',
      content: reply.text,
      createdAtUtc: new Date().toISOString(),
      citations: reply.citations,
    });
    conv.updatedAtUtc = new Date().toISOString();
    this.appendAudit('ChatAnswered', `conversation:${conv.id}`, {
      citations: reply.citations.length,
      demo: true,
    });

    yield { type: 'done', conversationId: conv.id };
  }

  // --- Documents, Reviews, Jobs ---

  listDocuments(params: URLSearchParams): PagedResult<DocumentSummary> {
    const page = Math.max(1, Number(params.get('page') ?? 1));
    const pageSize = Math.max(1, Number(params.get('pageSize') ?? 20));
    const search = (params.get('search') ?? '').trim().toLowerCase();
    const documentType = (params.get('documentType') ?? '').trim().toLowerCase();
    const status = (params.get('status') ?? '').trim().toLowerCase();
    const level = (params.get('level') ?? '').trim().toLowerCase();
    const source = (params.get('source') ?? '').trim().toLowerCase();
    const revision = (params.get('revision') ?? 'current').trim().toLowerCase();
    const metadataKey = (params.get('metadataKey') ?? '').trim().toLowerCase();
    const metadataValue = (params.get('metadataValue') ?? '').trim().toLowerCase();
    const sortBy = (params.get('sortBy') ?? '').trim().toLowerCase();
    const sortDirection = (params.get('sortDirection') ?? 'asc').trim().toLowerCase() === 'desc' ? -1 : 1;

    const filtered = this.documents.filter((d) => {
      if (revision === 'current' && !d.isCurrentRevision) return false;
      if (revision === 'superseded' && d.isCurrentRevision) return false;
      if (documentType && d.documentType.toLowerCase() !== documentType) return false;
      if (status && d.status.toLowerCase() !== status) return false;
      if (level && d.level.toLowerCase() !== level) return false;
      if (source && d.source.toLowerCase() !== source) return false;
      if (metadataKey && metadataValue) {
        const val = Object.entries(d.metadata).find(([k]) => k.toLowerCase() === metadataKey)?.[1];
        if (!val || !val.toLowerCase().includes(metadataValue)) return false;
      }
      if (search) {
        const haystack = `${d.title} ${d.fileName} ${d.documentType} ${Object.values(d.metadata).join(' ')}`.toLowerCase();
        if (!haystack.includes(search)) return false;
      }
      return true;
    });

    if (sortBy) {
      filtered.sort((a, b) => {
        const compareStr = (x: string, y: string) => x.localeCompare(y, undefined, { sensitivity: 'base' });
        let cmp = 0;
        switch (sortBy) {
          case 'title':
            cmp = compareStr(a.title, b.title);
            break;
          case 'filename':
            cmp = compareStr(a.fileName, b.fileName);
            break;
          case 'status':
            cmp = compareStr(a.status, b.status);
            break;
          case 'level':
            cmp = compareStr(a.level, b.level);
            break;
          case 'sizebytes':
            cmp = a.sizeBytes - b.sizeBytes;
            break;
          case 'createdat':
          case 'createdatutc':
            cmp = compareStr(a.createdAtUtc, b.createdAtUtc);
            break;
          case 'updatedat':
          case 'updatedatutc':
          default:
            cmp = compareStr(a.updatedAtUtc, b.updatedAtUtc);
            break;
        }
        return cmp * sortDirection;
      });
    }

    const start = (page - 1) * pageSize;
    const items: DocumentSummary[] = filtered.slice(start, start + pageSize).map((d) => ({
      id: d.id,
      source: d.source,
      externalId: d.externalId,
      title: d.title,
      fileName: d.fileName,
      extension: d.extension,
      detectedMimeType: d.detectedMimeType,
      sizeBytes: d.sizeBytes,
      level: d.level,
      status: d.status,
      documentType: d.documentType,
      isOutdated: d.isOutdated,
      createdAtUtc: d.createdAtUtc,
      updatedAtUtc: d.updatedAtUtc,
    }));

    return { items, totalCount: filtered.length, page, pageSize };
  }

  getDocument(id: string): DocumentDetail | null {
    return this.documents.find((d) => d.id === id) ?? null;
  }

  getDocumentPreview(id: string): DocumentPreviewDto | null {
    return this.previews[id] ?? null;
  }

  getDocumentChunks(id: string): DocumentChunkDto[] {
    return this.chunks[id] ?? [];
  }

  downloadDocumentBlob(id: string): Blob {
    const uploaded = this.uploadedBlobs.get(id);
    if (uploaded) {
      return uploaded;
    }

    const doc = this.getDocument(id);
    const preview = this.previews[id];
    const isPdf =
      doc?.extension.toLowerCase() === '.pdf' || doc?.detectedMimeType === 'application/pdf';

    if (isPdf) {
      const lines = (preview?.textContent ?? doc?.title ?? id)
        .split(/\r?\n/)
        .map((line) => line.replace(/[#*`|]/g, '').trim())
        .filter((line) => line.length > 0)
        .slice(0, 18);
      const pdfBytes = this.buildMinimalPdfBytes(doc?.title ?? id, lines);
      return new Blob([pdfBytes], { type: 'application/pdf' });
    }

    const content = preview?.textContent ?? `Synthetic demo document ${id}`;
    return new Blob([content], { type: doc?.detectedMimeType || 'text/plain;charset=utf-8' });
  }

  downloadDocumentArrayBuffer(id: string): ArrayBuffer {
    const doc = this.getDocument(id);
    const uploaded = this.uploadedBytes.get(id);
    const isPdf =
      doc?.extension.toLowerCase() === '.pdf' || doc?.detectedMimeType === 'application/pdf';
    if (uploaded && isPdf) {
      return uploaded.buffer.slice(uploaded.byteOffset, uploaded.byteOffset + uploaded.byteLength);
    }

    const preview = this.previews[id];
    const lines = (preview?.textContent ?? doc?.title ?? id)
      .split(/\r?\n/)
      .map((line) => line.replace(/[#*`|]/g, '').trim())
      .filter((line) => line.length > 0)
      .slice(0, 18);
    const bytes = this.buildMinimalPdfBytes(doc?.title ?? id, lines);
    return bytes.buffer.slice(bytes.byteOffset, bytes.byteOffset + bytes.byteLength);
  }

  uploadDocument(
    fileName: string,
    mimeType: string,
    sizeBytes: number,
    blob?: Blob | null,
    rawBytes?: Uint8Array<ArrayBuffer> | null,
  ) {
    const now = new Date().toISOString();
    const id = `doc-upload-${++this.nextId}`;
    const jobId = `job-upload-${this.nextId}`;
    const ext = fileName.includes('.') ? `.${fileName.split('.').pop()!.toLowerCase()}` : '.txt';
    const isPdf = ext === '.pdf' || mimeType === 'application/pdf';
    const isMarkdown = ext === '.md' || mimeType === 'text/markdown';
    const format = isPdf ? 'pdf' : isMarkdown ? 'markdown' : 'text';

    if (blob) {
      this.uploadedBlobs.set(id, blob);
    }
    if (rawBytes) {
      this.uploadedBytes.set(id, rawBytes);
    }

    const doc: DocumentDetail = {
      id,
      source: 'demo-uploads',
      externalId: fileName,
      title: fileName.replace(/\.[^.]+$/, ''),
      fileName,
      extension: ext,
      declaredMimeType: mimeType || 'text/plain',
      detectedMimeType: mimeType || 'text/plain',
      sizeBytes: Math.max(1, sizeBytes),
      contentHash: `demo-sha256-${this.nextId}`,
      level: 'L2Indexed',
      status: 'Indexed',
      documentType: 'Generic',
      metadata: { uploaded_in_demo: 'true' },
      warnings: [],
      parserName: isPdf ? 'PdfPig' : 'PlainText',
      parserVersion: '1.0.0',
      classificationConfidence: 0.9,
      classificationMethod: 'DemoUpload',
      classifierVersion: '1.0',
      extractorVersion: '1.0',
      revisionGroupId: null,
      revisionLabel: '1',
      isCurrentRevision: true,
      embeddingModel: 'qwen3-embedding:0.6b',
      indexProfile: 'docs',
      isOutdated: false,
      errorMessage: null,
      createdAtUtc: now,
      updatedAtUtc: now,
      version: 1,
      extractedFields: [],
      revisionHistory: [],
    };
    this.documents.unshift(doc);
    const decodedText =
      !isPdf && rawBytes && rawBytes.byteLength > 0
        ? new TextDecoder('utf-8').decode(rawBytes)
        : null;
    this.previews[id] = isPdf
      ? {
          id,
          title: doc.title,
          fileName,
          contentType: 'application/pdf',
          previewKind: 'pdf',
          textContent: null,
          supportsPdfRegionViewer: true,
        }
      : {
          id,
          title: doc.title,
          fileName,
          contentType: doc.detectedMimeType,
          previewKind: isMarkdown ? 'markdown' : 'text',
          textContent: decodedText ?? `Uploaded in GitHub Pages static demo: ${fileName} (${sizeBytes} bytes).`,
          supportsPdfRegionViewer: false,
        };
    this.jobs.unshift({
      id: jobId,
      source: 'demo-uploads',
      kind: 'Upload',
      status: 'Completed',
      discovered: 1,
      processed: 1,
      skipped: 0,
      failed: 0,
      deleted: 0,
      embeddingCalls: 1,
      requestedAtUtc: now,
      startedAtUtc: now,
      heartbeatAtUtc: now,
      completedAtUtc: now,
      errorMessage: null,
    });

    return {
      jobId,
      documentId: id,
      fileName,
      detectedMimeType: doc.detectedMimeType,
      declaredExtension: ext,
      detectedFormat: format,
      status: 'Completed',
    };
  }

  listReviewItems(params: URLSearchParams): PagedResult<ReviewItemDto> {
    const page = Math.max(1, Number(params.get('page') ?? 1));
    const pageSize = Math.max(1, Number(params.get('pageSize') ?? 20));
    const status = (params.get('status') ?? '').trim().toLowerCase();
    const filtered = this.reviewItems.filter((r) => !status || r.status.toLowerCase() === status);
    const start = (page - 1) * pageSize;
    return { items: filtered.slice(start, start + pageSize), totalCount: filtered.length, page, pageSize };
  }

  submitReviewDecision(
    id: string,
    body: { decision?: number; correctedValue?: string | null; decisionNote?: string | null; fieldName?: string | null },
  ):
    | { ok: true; value: ReviewItemDto }
    | { ok: false; status: 400 | 404 | 409; code: string; message: string } {
    if (body.decision !== 0 && body.decision !== 1 && body.decision !== 2) {
      return {
        ok: false,
        status: 400,
        code: 'ReviewItem.InvalidDecision',
        message: 'A valid review decision is required.',
      };
    }

    const item = this.reviewItems.find((r) => r.id === id);
    if (!item) {
      return { ok: false, status: 404, code: 'ReviewItem.NotFound', message: 'Review item was not found.' };
    }
    if (item.status !== 'Pending') {
      return {
        ok: false,
        status: 409,
        code: 'ReviewItem.AlreadyResolved',
        message: `Review item '${item.id}' is already resolved.`,
      };
    }

    const now = new Date().toISOString();
    const decisionName = body.decision === 1 ? 'Correct' : body.decision === 2 ? 'Reject' : 'Accept';
    const statusName = body.decision === 1 ? 'Corrected' : body.decision === 2 ? 'Rejected' : 'Accepted';
    const reviewer = `user:${DEMO_USER.subject}`;
    item.status = statusName;
    item.decision = decisionName;
    item.reviewer = reviewer;
    item.decisionNote = body.decisionNote ?? null;
    item.correctedValue = decisionName === 'Correct' ? (body.correctedValue ?? null) : null;
    item.resolvedAtUtc = now;

    const doc = this.documents.find((d) => d.id === item.documentId);
    if (doc && decisionName !== 'Reject') {
      doc.status = 'Indexed';
      if (decisionName === 'Correct') {
        const fieldKey = body.fieldName?.trim() || item.fieldName;
        if (fieldKey && body.correctedValue) {
          const trimmed = body.correctedValue.trim();
          this.reviewCorrectionFields.set(item.id, fieldKey);
          doc.metadata[fieldKey] = trimmed;
          const extracted = doc.extractedFields.find(
            (f) => f.fieldName.toLowerCase() === fieldKey.toLowerCase(),
          );
          if (extracted) {
            extracted.value = trimmed;
            extracted.normalizedValue = trimmed;
            extracted.confidence = 1.0;
            extracted.isHumanCorrected = true;
            extracted.correctedBy = reviewer;
            extracted.correctedAtUtc = now;
            extracted.version += 1;
          }
        }
      }
    }
    this.appendAudit('MetadataCorrectionApplied', `review:${id}`, { decision: decisionName });
    return { ok: true, value: item };
  }

  listJobs(params: URLSearchParams): PagedResult<IngestionJobSummary> {
    const page = Math.max(1, Number(params.get('page') ?? 1));
    const pageSize = Math.max(1, Number(params.get('pageSize') ?? 20));
    const source = (params.get('source') ?? '').trim().toLowerCase();
    const filtered = this.jobs.filter((j) => !source || j.source.toLowerCase() === source);
    const start = (page - 1) * pageSize;
    return { items: filtered.slice(start, start + pageSize), totalCount: filtered.length, page, pageSize };
  }

  getJob(id: string): IngestionJobSummary | null {
    return this.jobs.find((j) => j.id === id) ?? null;
  }

  startJob(source: string): { id: string } {
    const now = new Date().toISOString();
    const id = `job-demo-${++this.nextId}`;
    this.jobs.unshift({
      id,
      source: source || 'plant-drawings',
      kind: 'IncrementalSync',
      status: 'Completed',
      discovered: 4,
      processed: 4,
      skipped: 0,
      failed: 0,
      deleted: 0,
      embeddingCalls: 12,
      requestedAtUtc: now,
      startedAtUtc: now,
      heartbeatAtUtc: now,
      completedAtUtc: now,
      errorMessage: null,
    });
    return { id };
  }

  reprocess(source?: string | null, onlyOutdated = false): { jobIds: string[]; queuedJobIds: string[] } {
    const sourceKey = source?.trim() || null;
    const eligible = this.documents.filter((d) => {
      if (sourceKey && d.source.toLowerCase() !== sourceKey.toLowerCase()) return false;
      if (onlyOutdated && !d.isOutdated) return false;
      return true;
    });

    if (onlyOutdated && eligible.length === 0 && !sourceKey) {
      return { jobIds: [], queuedJobIds: [] };
    }

    for (const doc of eligible) {
      doc.isOutdated = false;
    }

    const now = new Date().toISOString();
    const id = `job-demo-${++this.nextId}`;
    this.jobs.unshift({
      id,
      source: sourceKey ?? 'all-sources',
      kind: onlyOutdated ? 'ReprocessOutdated' : 'ReprocessAll',
      status: 'Completed',
      discovered: eligible.length,
      processed: eligible.length,
      skipped: 0,
      failed: 0,
      deleted: 0,
      embeddingCalls: eligible.length * 3,
      requestedAtUtc: now,
      startedAtUtc: now,
      heartbeatAtUtc: now,
      completedAtUtc: now,
      errorMessage: null,
    });
    return { jobIds: [id], queuedJobIds: [id] };
  }

  // --- Approvals & Workflows ---

  listApprovals(): ApprovalSummaryDto[] {
    return this.approvals.map((a) => ({
      id: a.id,
      workflowRunId: a.workflowRunId,
      toolName: a.toolName,
      targetResource: a.targetResource,
      targetVersionETag: a.targetVersionETag,
      status: a.status,
      requesterPrincipal: a.requesterPrincipal,
      approverPrincipal: a.approverPrincipal,
      executorPrincipal: a.executorPrincipal,
      expiresAtUtc: a.expiresAtUtc,
      createdAtUtc: a.createdAtUtc,
      decidedAtUtc: a.decidedAtUtc,
      executedAtUtc: a.executedAtUtc,
      rowVersion: a.rowVersion,
      separationOfDutiesEnforced: a.separationOfDutiesEnforced,
    }));
  }

  getApproval(id: string): ApprovalDetailDto | null {
    return this.approvals.find((a) => a.id === id) ?? null;
  }

  decideApproval(
    id: string,
    body: {
      action?: number;
      expectedRowVersion?: number;
      expectedPayloadHash?: string | null;
      editedArgsJson?: string | null;
      decisionNote?: string | null;
    },
  ):
    | { ok: true; value: DecideApprovalOutcomeDto }
    | { ok: false; status: 400 | 403 | 404 | 409; code: string; message: string; approval?: ApprovalDetailDto } {
    if (body.action !== 0 && body.action !== 1 && body.action !== 2 && body.action !== 3) {
      return {
        ok: false,
        status: 400,
        code: 'workflow.invalid_action',
        message: 'A valid approval decision action is required.',
      };
    }

    const approval = this.approvals.find((a) => a.id === id);
    if (!approval) {
      return {
        ok: false,
        status: 404,
        code: 'workflow.approval_not_found',
        message: 'Approval request was not found.',
      };
    }

    const callerPrincipal = `user:${DEMO_USER.subject}`;
    if (
      approval.separationOfDutiesEnforced &&
      approval.requesterPrincipal.toLowerCase() === callerPrincipal.toLowerCase()
    ) {
      return {
        ok: false,
        status: 403,
        code: 'workflow.separation_of_duties_violation',
        message: 'Requester cannot approve or reject their own approval request.',
      };
    }

    if (
      (body.expectedRowVersion !== undefined && body.expectedRowVersion !== approval.rowVersion) ||
      (body.expectedPayloadHash !== undefined &&
        body.expectedPayloadHash !== null &&
        body.expectedPayloadHash !== approval.payloadHash)
    ) {
      return {
        ok: false,
        status: 409,
        code: 'workflow.stale_confirmation',
        message: 'Approval request was modified since it was reviewed. Refresh and confirm the updated diff.',
        approval,
      };
    }

    const terminalStatuses = new Set(['Executed', 'Rejected', 'Expired', 'Failed']);
    if (terminalStatuses.has(approval.status)) {
      return {
        ok: false,
        status: 409,
        code: 'workflow.invalid_state',
        message: `Approval request is already in terminal state '${approval.status}'.`,
      };
    }

    const nowMs = Date.now();
    if (Date.parse(approval.expiresAtUtc) <= nowMs) {
      return {
        ok: false,
        status: 409,
        code: 'workflow.approval_expired',
        message: 'Approval request has expired.',
      };
    }

    if (body.action === 1 && !body.editedArgsJson?.trim()) {
      return {
        ok: false,
        status: 400,
        code: 'workflow.invalid_edited_args',
        message: 'EditedArgsJson is required for EditAndApprove.',
      };
    }

    if (body.action === 0 && approval.status !== 'Pending') {
      return {
        ok: false,
        status: 409,
        code: 'workflow.invalid_state',
        message: `Cannot approve approval request in state '${approval.status}'.`,
      };
    }

    if (
      body.action === 1 &&
      approval.status !== 'Pending' &&
      approval.status !== 'ReconfirmationRequired'
    ) {
      return {
        ok: false,
        status: 409,
        code: 'workflow.invalid_state',
        message: `Cannot edit approval request in state '${approval.status}'.`,
      };
    }

    if (body.action === 2 && approval.status !== 'ReconfirmationRequired') {
      return {
        ok: false,
        status: 409,
        code: 'workflow.invalid_state',
        message: `Cannot confirm approval request in state '${approval.status}'.`,
      };
    }

    const now = new Date(nowMs).toISOString();
    approval.rowVersion += 1;
    approval.approverPrincipal = callerPrincipal;
    approval.decisionNote = body.decisionNote ?? approval.decisionNote;
    approval.decidedAtUtc = now;

    if (body.action === 3) {
      approval.status = 'Rejected';
    } else if (body.action === 1) {
      const editedArgsJson = body.editedArgsJson!;
      approval.editedArgsJson = editedArgsJson;
      approval.finalValidatedArgsJson = editedArgsJson;
      approval.afterStateJson = editedArgsJson;
      approval.payloadHash = `sha256:${approval.id}-v${approval.rowVersion}`;
      approval.status = 'ReconfirmationRequired';

      const wf = this.workflows[approval.workflowRunId];
      if (wf) {
        wf.status = 'WaitingForApproval';
        wf.updatedAtUtc = now;
        wf.steps.push({
          id: `step-${++this.nextId}`,
          ordinal: wf.steps.length + 1,
          stepName: 'Reconfirmation Required',
          status: 'WaitingForApproval',
          summaryJson: JSON.stringify({ approvalId: approval.id, status: approval.status }),
          createdAtUtc: now,
        });
      }

      this.appendAudit('ToolApprovalReconfirmationRequired', `approval:${approval.id}`, {
        tool: approval.toolName,
        target: approval.targetResource,
        status: approval.status,
      });
      this.emitApprovalEvent(approval, now);
      return {
        ok: true,
        value: {
          approval,
          executionResponseJson: null,
          reconfirmationRequired: true,
          reauthorizationRequired: false,
        },
      };
    } else {
      approval.status = 'Executed';
      approval.executorPrincipal = callerPrincipal;
      approval.executionIntentRecordedAtUtc = now;
      approval.executedAtUtc = now;
    }

    const wf = this.workflows[approval.workflowRunId];
    if (wf) {
      wf.status = approval.status === 'Rejected' ? 'Cancelled' : 'Completed';
      wf.updatedAtUtc = now;
      wf.steps.push({
        id: `step-${++this.nextId}`,
        ordinal: wf.steps.length + 1,
        stepName: approval.status === 'Rejected' ? 'Approval Rejected' : 'Write Tool Executed (Demo)',
        status: approval.status === 'Rejected' ? 'Cancelled' : 'Completed',
        summaryJson: JSON.stringify({ approvalId: approval.id, status: approval.status }),
        createdAtUtc: now,
      });
    }

    this.appendAudit(
      approval.status === 'Rejected' ? 'ToolApprovalRejected' : 'ToolApprovalExecuted',
      `approval:${approval.id}`,
      { tool: approval.toolName, target: approval.targetResource, status: approval.status },
    );
    this.emitApprovalEvent(approval, now);

    return {
      ok: true,
      value: {
        approval,
        executionResponseJson:
          approval.status === 'Executed'
            ? JSON.stringify({ id: `CR-${++this.nextId}`, target: approval.targetResource, status: 'Created (Demo)' })
            : null,
        reconfirmationRequired: false,
        reauthorizationRequired: false,
      },
    };
  }

  reauthorizeApproval(
    id: string,
    body: { expectedRowVersion: number; expectedPayloadHash: string },
  ):
    | { ok: true; value: DecideApprovalOutcomeDto }
    | { ok: false; status: 400 | 403 | 404 | 409; code: string; message: string; approval?: ApprovalDetailDto } {
    const approval = this.approvals.find((a) => a.id === id);
    if (!approval) {
      return {
        ok: false,
        status: 404,
        code: 'workflow.approval_not_found',
        message: 'Approval request was not found.',
      };
    }

    const callerPrincipal = `user:${DEMO_USER.subject}`;
    if (
      approval.separationOfDutiesEnforced &&
      approval.requesterPrincipal.toLowerCase() === callerPrincipal.toLowerCase()
    ) {
      return {
        ok: false,
        status: 403,
        code: 'workflow.separation_of_duties_violation',
        message: 'Requester cannot approve or reject their own approval request.',
      };
    }

    if (
      body.expectedRowVersion !== approval.rowVersion ||
      body.expectedPayloadHash !== approval.payloadHash
    ) {
      return {
        ok: false,
        status: 409,
        code: 'workflow.stale_confirmation',
        message: 'Approval request was modified since it was reviewed. Refresh and confirm the updated diff.',
        approval,
      };
    }

    if (approval.status !== 'AwaitingReauthorization') {
      return {
        ok: false,
        status: 409,
        code: 'workflow.invalid_state',
        message: `Approval request is not awaiting reauthorization (current state: '${approval.status}').`,
      };
    }

    const nowMs = Date.now();
    const now = new Date(nowMs).toISOString();
    if (Date.parse(approval.expiresAtUtc) <= nowMs) {
      approval.status = 'Expired';
      approval.rowVersion += 1;
      this.appendAudit('ToolApprovalExpired', `approval:${approval.id}`, {
        tool: approval.toolName,
        target: approval.targetResource,
        status: approval.status,
      });
      this.emitApprovalEvent(approval, now);
      return {
        ok: false,
        status: 409,
        code: 'workflow.approval_expired',
        message: 'Approval request expired before reauthorization.',
      };
    }

    // Preserve approval.idempotencyKey across reauthorization and dispatch.
    const preservedIdempotencyKey = approval.idempotencyKey;
    approval.rowVersion += 1;
    approval.approverPrincipal = callerPrincipal;
    approval.executorPrincipal = callerPrincipal;
    approval.decidedAtUtc = now;
    approval.executionIntentRecordedAtUtc = now;
    approval.executedAtUtc = now;
    approval.status = 'Executed';
    approval.idempotencyKey = preservedIdempotencyKey;

    const wf = this.workflows[approval.workflowRunId];
    if (wf) {
      wf.status = 'Completed';
      wf.updatedAtUtc = now;
      wf.steps.push({
        id: `step-${++this.nextId}`,
        ordinal: wf.steps.length + 1,
        stepName: 'Write Tool Executed After Reauthorization (Demo)',
        status: 'Completed',
        summaryJson: JSON.stringify({
          approvalId: approval.id,
          status: approval.status,
          idempotencyKey: preservedIdempotencyKey,
        }),
        createdAtUtc: now,
      });
    }

    this.appendAudit('ToolApprovalReauthorized', `approval:${approval.id}`, {
      tool: approval.toolName,
      target: approval.targetResource,
      status: approval.status,
      idempotencyKey: preservedIdempotencyKey,
    });
    this.emitApprovalEvent(approval, now);

    return {
      ok: true,
      value: {
        approval,
        executionResponseJson: JSON.stringify({
          id: `CR-${++this.nextId}`,
          target: approval.targetResource,
          idempotencyKey: preservedIdempotencyKey,
          status: 'Created (Demo)',
        }),
        reconfirmationRequired: false,
        reauthorizationRequired: false,
      },
    };
  }

  getWorkflowRun(id: string): WorkflowRunDto | null {
    return this.workflows[id] ?? null;
  }

  // --- Service Graph ---

  getGraphLimits(): GraphLimitsDto {
    return { maxDepth: 4, maxNodes: 50, maxEdges: 100 };
  }

  searchGraphNodes(q: string): GraphNodeSummaryDto[] {
    const term = q.trim().toLowerCase();
    if (!term) return this.graph.nodes;
    return this.graph.nodes.filter(
      (n) =>
        n.displayName.toLowerCase().includes(term) ||
        n.canonicalKey.toLowerCase().includes(term) ||
        n.kind.toLowerCase().includes(term),
    );
  }

  getGraphImpact(nodeId: string, direction: GraphDirection, depth: number): GraphImpactResultDto | null {
    const startSummary = this.graph.nodes.find((n) => n.id === nodeId);
    if (!startSummary) return null;

    const appliedDepth = Math.max(1, Math.min(4, depth));
    const visited = new Map<string, number>([[nodeId, 0]]);
    const collectedEdgeIds = new Set<string>();

    const traverse = (dir: 'upstream' | 'downstream') => {
      const localVisited = new Map<string, number>([[nodeId, 0]]);
      const queue: Array<{ id: string; hop: number }> = [{ id: nodeId, hop: 0 }];

      while (queue.length > 0) {
        const current = queue.shift()!;
        if (current.hop >= appliedDepth) continue;

        for (const edge of this.graph.edges) {
          const isMatch =
            dir === 'downstream' ? edge.fromNodeId === current.id : edge.toNodeId === current.id;
          if (!isMatch) continue;

          collectedEdgeIds.add(edge.id);
          const neighbor = dir === 'downstream' ? edge.toNodeId : edge.fromNodeId;
          const nextHop = current.hop + 1;
          if (!localVisited.has(neighbor)) {
            localVisited.set(neighbor, nextHop);
            queue.push({ id: neighbor, hop: nextHop });
          }
          const existingHop = visited.get(neighbor);
          if (existingHop === undefined || nextHop < existingHop) {
            visited.set(neighbor, nextHop);
          }
        }
      }
    };

    if (direction === 'upstream' || direction === 'both') {
      traverse('upstream');
    }
    if (direction === 'downstream' || direction === 'both') {
      traverse('downstream');
    }

    const nodes: GraphNodeDto[] = this.graph.nodes
      .filter((n) => visited.has(n.id))
      .map((n) => ({ ...n, hop: visited.get(n.id)! }));
    const edges = this.graph.edges.filter((e) => collectedEdgeIds.has(e.id));

    return {
      start: { ...startSummary, hop: 0 },
      direction,
      requestedDepth: depth,
      appliedDepth,
      maxDepth: 4,
      nodes,
      edges,
      truncated: false,
      truncationReason: null,
    };
  }

  getGraphEdgeEvidence(edgeId: string): GraphEdgeEvidenceDto | null {
    return this.graph.evidence[edgeId] ?? null;
  }

  // --- API Contracts ---

  listContracts(params: URLSearchParams): ApiContractPageDto {
    const page = Math.max(1, Number(params.get('page') ?? 1));
    const pageSize = Math.max(1, Number(params.get('pageSize') ?? 20));
    const kind = (params.get('kind') ?? '').trim().toLowerCase();
    const path = (params.get('path') ?? '').trim().toLowerCase();

    const filtered = this.contracts.filter((c) => {
      if (kind && c.contractKind.toLowerCase() !== kind) return false;
      if (path && !c.relativePath.toLowerCase().includes(path) && !(c.title ?? '').toLowerCase().includes(path)) {
        return false;
      }
      return true;
    });

    const start = (page - 1) * pageSize;
    const items: ApiContractSummaryDto[] = filtered.slice(start, start + pageSize).map((c) => ({
      id: c.id,
      repositoryId: c.repositoryId,
      sourceName: c.sourceName,
      relativePath: c.relativePath,
      contractKind: c.contractKind,
      specVersion: c.specVersion,
      title: c.title,
      version: c.version,
      commitSha: c.commitSha,
      operationCount: c.operations.length,
      updatedAtUtc: c.updatedAtUtc,
    }));

    return { items, totalCount: filtered.length, page, pageSize };
  }

  getContract(id: string): ApiContractDetailDto | null {
    return this.contracts.find((c) => c.id === id) ?? null;
  }

  // --- Code Explorer ---

  listRepositories(): CodeRepositoryDto[] {
    return this.code.repositories;
  }

  syncRepository(name: string): CodeSyncResultDto {
    const repo = this.code.repositories.find((r) => r.name === name);
    const now = new Date().toISOString();
    if (repo) repo.updatedAtUtc = now;
    return {
      repositoryName: name,
      commitSha: repo?.lastSyncedCommitSha ?? 'a1b2c3d4e5f6a1b2c3d4e5f6a1b2c3d4e5f6a1b2',
      mode: 'Unchanged',
      filesProcessed: 0,
      filesRemoved: 0,
    };
  }

  searchCodeSymbols(params: URLSearchParams): CodeSymbolDto[] {
    const q = (params.get('q') ?? '').trim().toLowerCase();
    const repo = (params.get('repo') ?? '').trim().toLowerCase();
    const language = (params.get('language') ?? '').trim().toLowerCase();
    const kind = (params.get('kind') ?? '').trim().toLowerCase();

    return this.code.symbols.filter((s) => {
      if (repo && s.repositoryName.toLowerCase() !== repo) return false;
      if (kind && s.kind.toLowerCase() !== kind) return false;
      if (language) {
        const snap = this.getCodeSnapshot(s.repositoryName, s.commitSha, s.relativePath);
        const symLang = (snap?.language ?? (s.relativePath.endsWith('.cs') ? 'csharp' : '')).toLowerCase();
        if (symLang !== language) return false;
      }
      if (q) {
        const hay = `${s.fullyQualifiedName} ${s.signature} ${s.relativePath} ${s.docComment ?? ''}`.toLowerCase();
        if (!hay.includes(q)) return false;
      }
      return true;
    });
  }

  getCodeSnapshot(repo: string, commit: string, relativePath: string): CodeSnapshotDto | null {
    const exact = this.code.snapshots[`${repo}/${commit}/${relativePath}`];
    if (exact) return exact;
    return (
      Object.values(this.code.snapshots).find(
        (s) => s.repositoryName === repo && s.relativePath === relativePath,
      ) ?? null
    );
  }

  // --- Audit, Evaluation, Privacy DSR ---

  listAuditEntries(params: URLSearchParams): AuditEntryDto[] {
    const actor = (params.get('actor') ?? '').trim().toLowerCase();
    const actionType = (params.get('actionType') ?? '').trim().toLowerCase();
    const tool = (params.get('tool') ?? '').trim().toLowerCase();
    const from = (params.get('from') ?? '').trim();
    const to = (params.get('to') ?? '').trim();
    const limitParam = Number(params.get('limit') ?? 0);

    const filtered = [...this.auditEntries]
      .reverse()
      .filter((e) => {
        if (actor && !e.actorPrincipal.toLowerCase().includes(actor)) return false;
        if (actionType && !e.actionType.toLowerCase().includes(actionType)) return false;
        if (from && e.occurredAtUtc < from) return false;
        if (to && e.occurredAtUtc > to) return false;
        if (tool) {
          let matchedTool = false;
          if (e.payloadJson) {
            try {
              const parsed = JSON.parse(e.payloadJson) as { tool?: unknown; toolName?: unknown };
              const candidate = String(parsed.tool ?? parsed.toolName ?? '').toLowerCase();
              matchedTool = candidate.includes(tool);
            } catch {
              matchedTool = e.payloadJson.toLowerCase().includes(tool);
            }
          }
          if (!matchedTool) return false;
        }
        return true;
      });

    return limitParam > 0 ? filtered.slice(0, limitParam) : filtered;
  }

  verifyAuditChain(): AuditVerificationDto {
    return {
      status: 'Valid',
      message: `All ${this.auditEntries.length} hash-chained audit entries verified intact.`,
      checkedEntries: this.auditEntries.length,
      missingPayloads: 0,
      brokenAtSequence: null,
    };
  }

  exportAuditBlob(format: string, params: URLSearchParams): Blob {
    const entries = this.listAuditEntries(params);
    if (format === 'csv') {
      const header = 'sequenceNumber,occurredAtUtc,actorPrincipal,actionType,resourceId,entryHash';
      const rows = entries.map((e) =>
        [
          this.escapeCsv(String(e.sequenceNumber)),
          this.escapeCsv(e.occurredAtUtc),
          this.escapeCsv(e.actorPrincipal),
          this.escapeCsv(e.actionType),
          this.escapeCsv(e.resourceId),
          this.escapeCsv(e.entryHash),
        ].join(','),
      );
      return new Blob([[header, ...rows].join('\n')], { type: 'text/csv;charset=utf-8' });
    }
    return new Blob([JSON.stringify(entries, null, 2)], { type: 'application/json;charset=utf-8' });
  }

  listEvalRuns(): EvalRunSummaryDto[] {
    return [...this.evalRuns].reverse();
  }

  runEval(mode: string): EvalRunSummaryDto {
    const run: EvalRunSummaryDto = {
      id: `eval-run-${++this.nextId}`,
      runAtUtc: new Date().toISOString(),
      mode: mode || 'smoke',
      datasetVersion: 'golden-v1.1',
      modelName: 'llama3.2:3b',
      promptVersion: 'v2.1',
      indexVersion: 'qwen3-1024-v1',
      status: 'Passed',
      regressionDetected: false,
      metrics: [
        { name: 'recall@10', value: 0.96, threshold: 0.85, outcome: 'Passed', note: 'In-browser demo evaluation' },
        { name: 'citation_precision', value: 0.97, threshold: 0.9, outcome: 'Passed', note: 'Strict grounded spans' },
        { name: 'acl_zero_leak', value: 1.0, threshold: 1.0, outcome: 'Passed', note: '0 unauthorized chunks' },
      ],
    };
    this.evalRuns.push(run);
    return run;
  }

  compareEvalRuns(baselineId: string, candidateId: string): EvalComparisonDto {
    const baseline = this.evalRuns.find((r) => r.id === baselineId) ?? this.evalRuns[0];
    const candidate = this.evalRuns.find((r) => r.id === candidateId) ?? this.evalRuns[this.evalRuns.length - 1];
    const deltas = baseline.metrics.map((bm) => {
      const cm = candidate.metrics.find((m) => m.name === bm.name);
      const delta =
        typeof bm.value === 'number' && typeof cm?.value === 'number'
          ? Number((cm.value - bm.value).toFixed(4))
          : null;
      return {
        name: bm.name,
        baselineValue: bm.value ?? null,
        candidateValue: cm?.value ?? null,
        delta,
        baselineOutcome: bm.outcome,
        candidateOutcome: cm?.outcome ?? 'Unmeasured',
      };
    });
    return { baseline, candidate, deltas };
  }

  listDsrs(subjectId?: string | null): DataSubjectRequestResponse[] {
    const filter = (subjectId ?? '').trim().toLowerCase();
    if (!filter) {
      return [...this.dsrs];
    }
    return this.dsrs.filter((d) => d.subjectId.toLowerCase() === filter);
  }

  getDsr(id: string): DataSubjectRequestResponse | null {
    return this.dsrs.find((d) => d.id === id) ?? null;
  }

  createDsr(payload: CreateDataSubjectRequestPayload): DataSubjectRequestResponse {
    const now = new Date().toISOString();
    const targetSubject = payload.subjectId?.trim() || DEMO_USER.subject;
    const completedSteps =
      payload.type === 'Delete'
        ? [
            'conversations',
            'feedback',
            'approvals',
            'workflows',
            'review_items',
            'extracted_pii_fields',
            'document_metadata',
          ]
        : [
            'conversations',
            'approvals',
            'workflows',
            'review_items',
            'extracted_pii_fields',
            'document_metadata',
            'audit_references',
          ];
    let deletedConversations = 0;
    let redactedApprovals = 0;
    let redactedWorkflows = 0;
    let redactedReviewItems = 0;
    let redactedPiiFields = 0;

    if (payload.type === 'Delete') {
      const normalizedTarget = targetSubject.toLowerCase();
      const targetPrincipal = `user:${normalizedTarget}`;

      if (normalizedTarget === DEMO_USER.subject.toLowerCase()) {
        deletedConversations = this.conversations.length;
        this.conversations.length = 0;
      }

      // Invalidate any cached export blobs for this subject so earlier exports cannot serve deleted data.
      for (const existingDsr of this.dsrs) {
        if (existingDsr.subjectId.toLowerCase() === normalizedTarget) {
          this.dsrExports.delete(existingDsr.id);
        }
      }

      for (const approval of this.approvals) {
        let changed = false;
        let matchedSubject = false;
        if (approval.requesterPrincipal.toLowerCase() === targetPrincipal) {
          approval.requesterPrincipal = '[redacted]';
          changed = true;
          matchedSubject = true;
        }
        if (approval.approverPrincipal?.toLowerCase() === targetPrincipal) {
          approval.approverPrincipal = '[redacted]';
          changed = true;
          matchedSubject = true;
        }
        if (approval.executorPrincipal?.toLowerCase() === targetPrincipal) {
          approval.executorPrincipal = '[redacted]';
          changed = true;
          matchedSubject = true;
        }
        if (matchedSubject) {
          if (approval.decisionNote !== null && approval.decisionNote !== undefined && approval.decisionNote !== '[redacted]') {
            approval.decisionNote = '[redacted]';
            changed = true;
          }
          const jsonKeys = [
            'beforeStateJson',
            'afterStateJson',
            'finalValidatedArgsJson',
            'editedArgsJson',
          ] as const;
          for (const key of jsonKeys) {
            const raw = approval[key];
            if (typeof raw === 'string' && raw.length > 0) {
              const redacted = this.redactJsonMatchingSubject(raw, normalizedTarget);
              if (redacted.changed) {
                approval[key] = redacted.value;
                changed = true;
              }
            }
          }
        }
        if (changed) {
          redactedApprovals += 1;
        }
      }

      for (const workflow of Object.values(this.workflows)) {
        if (workflow.requesterPrincipal.toLowerCase() === targetPrincipal) {
          workflow.requesterPrincipal = '[redacted]';
          redactedWorkflows += 1;
        }
      }

      const personalDataKeysByDoc = new Map<string, Set<string>>();
      for (const doc of this.documents) {
        personalDataKeysByDoc.set(doc.id, this.getPersonalDataKeys(doc));
      }

      for (const item of this.reviewItems) {
        let itemChanged = false;
        if (item.reviewer?.toLowerCase() === targetPrincipal) {
          item.reviewer = '[redacted]';
          itemChanged = true;
        }
        const docPersonalDataKeys = personalDataKeysByDoc.get(item.documentId);
        const targetFieldKey = (this.reviewCorrectionFields.get(item.id) ?? item.fieldName)?.toLowerCase();
        if (
          item.correctedValue &&
          targetFieldKey &&
          docPersonalDataKeys?.has(targetFieldKey) &&
          item.correctedValue.toLowerCase().includes(normalizedTarget)
        ) {
          item.correctedValue = '[redacted]';
          itemChanged = true;
          redactedPiiFields += 1;
        }
        if (itemChanged) {
          redactedReviewItems += 1;
        }
      }

      for (const doc of this.documents) {
        const personalDataKeys = personalDataKeysByDoc.get(doc.id) ?? new Set<string>();
        const redactedFieldKeys = new Set<string>();
        for (const field of doc.extractedFields) {
          if (
            field.isPersonalData &&
            (field.value.toLowerCase().includes(normalizedTarget) ||
              field.correctedBy?.toLowerCase() === targetPrincipal)
          ) {
            field.value = '[redacted]';
            field.normalizedValue = '[redacted]';
            field.correctedBy = field.correctedBy?.toLowerCase() === targetPrincipal ? '[redacted]' : field.correctedBy;
            redactedFieldKeys.add(field.fieldName.toLowerCase());
            for (const metaKey of Object.keys(doc.metadata)) {
              if (metaKey.toLowerCase() === field.fieldName.toLowerCase()) {
                doc.metadata[metaKey] = '[redacted]';
              }
            }
            redactedPiiFields += 1;
          }
        }

        for (const [key, val] of Object.entries(doc.metadata)) {
          const normalizedKey = key.toLowerCase();
          if (
            personalDataKeys.has(normalizedKey) &&
            !redactedFieldKeys.has(normalizedKey) &&
            val.toLowerCase().includes(normalizedTarget)
          ) {
            doc.metadata[key] = '[redacted]';
            redactedPiiFields += 1;
          }
        }
      }
    }

    const dsr: DataSubjectRequestResponse = {
      id: `dsr-demo-${++this.nextId}`,
      type: payload.type,
      subjectId: targetSubject,
      status: 'Completed',
      requestedBy: `user:${DEMO_USER.subject}`,
      requestedAtUtc: now,
      completedAtUtc: now,
      failureReason: null,
      completedSteps,
    };
    this.dsrs.unshift(dsr);
    this.appendAudit('DataSubjectRequestCompleted', `dsr:${dsr.id}`, {
      type: dsr.type,
      deletedConversations,
      redactedApprovals,
      redactedWorkflows,
      redactedReviewItems,
      redactedPiiFields,
    });
    if (payload.type === 'Export') {
      this.dsrExports.set(dsr.id, this.buildDsrExportJson(dsr.id, targetSubject));
    }
    return dsr;
  }

  downloadDsrExportBlob(id: string): Blob {
    const cached = this.dsrExports.get(id);
    if (cached) {
      return new Blob([cached], { type: 'application/json;charset=utf-8' });
    }
    const dsr = this.getDsr(id);
    const subjectId = dsr?.subjectId ?? DEMO_USER.subject;
    return new Blob([this.buildDsrExportJson(id, subjectId)], {
      type: 'application/json;charset=utf-8',
    });
  }

  private buildDsrExportJson(requestId: string, subjectId: string): string {
    const normalizedSubject = subjectId.toLowerCase();
    const principal = `user:${normalizedSubject}`;
    const conversations =
      normalizedSubject === DEMO_USER.subject.toLowerCase() ? this.conversations : [];
    const approvals = this.approvals.filter(
      (a) =>
        a.requesterPrincipal.toLowerCase() === principal ||
        a.approverPrincipal?.toLowerCase() === principal ||
        a.executorPrincipal?.toLowerCase() === principal,
    );
    const workflows = Object.values(this.workflows).filter(
      (w) => w.requesterPrincipal.toLowerCase() === principal,
    );
    const personalDataKeysByDoc = new Map<string, Set<string>>();
    for (const doc of this.documents) {
      personalDataKeysByDoc.set(doc.id, this.getPersonalDataKeys(doc));
    }
    const reviewItems = this.reviewItems.filter((item) => {
      if (item.reviewer?.toLowerCase() === principal) {
        return true;
      }
      const docPersonalDataKeys = personalDataKeysByDoc.get(item.documentId);
      const targetFieldKey = (this.reviewCorrectionFields.get(item.id) ?? item.fieldName)?.toLowerCase();
      return Boolean(
        item.correctedValue &&
          targetFieldKey &&
          docPersonalDataKeys?.has(targetFieldKey) &&
          item.correctedValue.toLowerCase().includes(normalizedSubject),
      );
    });
    const auditEntries = this.auditEntries.filter(
      (e) => e.actorPrincipal.toLowerCase() === principal,
    );
    const extractedPiiFields: Array<{ documentId: string; fieldName: string; value: string }> = [];
    for (const d of this.documents) {
      const seenKeys = new Set<string>();
      for (const f of d.extractedFields) {
        if (
          f.isPersonalData &&
          (f.value.toLowerCase().includes(normalizedSubject) ||
            f.correctedBy?.toLowerCase() === principal)
        ) {
          extractedPiiFields.push({ documentId: d.id, fieldName: f.fieldName, value: f.value });
          seenKeys.add(f.fieldName.toLowerCase());
        }
      }
      const personalDataKeys = personalDataKeysByDoc.get(d.id) ?? new Set<string>();
      for (const [key, val] of Object.entries(d.metadata)) {
        const normalizedKey = key.toLowerCase();
        if (
          personalDataKeys.has(normalizedKey) &&
          !seenKeys.has(normalizedKey) &&
          val.toLowerCase().includes(normalizedSubject)
        ) {
          extractedPiiFields.push({ documentId: d.id, fieldName: key, value: val });
        }
      }
    }

    return JSON.stringify(
      {
        requestId,
        subjectId,
        exportedAtUtc: new Date().toISOString(),
        exportedInDemo: true,
        conversations,
        approvals,
        workflows,
        reviewItems,
        auditEntries,
        extractedPiiFields,
      },
      null,
      2,
    );
  }

  // --- Admin ---

  listAdminSources(): AdminSourceDto[] {
    return this.admin.sources;
  }

  upsertAdminSource(name: string, req: UpsertAdminSourceRequest): AdminSourceDto {
    const next: AdminSourceDto = { name, ...req, updatedAtUtc: new Date().toISOString() };
    const idx = this.admin.sources.findIndex((s) => s.name === name);
    if (idx >= 0) this.admin.sources[idx] = next;
    else this.admin.sources.push(next);
    return next;
  }

  updateAdminSourceEgress(name: string, req: AdminSourceExternalEgressRequest): AdminSourceDto | null {
    const src = this.admin.sources.find((s) => s.name === name);
    if (!src) return null;
    Object.assign(src, req, { updatedAtUtc: new Date().toISOString() });
    return src;
  }

  listAdminJobs(params: URLSearchParams): { items: AdminJobDto[]; totalCount: number } {
    const status = (params.get('status') ?? '').trim().toLowerCase();
    const source = (params.get('source') ?? '').trim().toLowerCase();
    const offset = Math.max(0, Number(params.get('offset') ?? 0));
    const limit = Math.max(1, Number(params.get('limit') ?? 50));

    const filtered = this.jobs.filter((j) => {
      if (status && j.status.toLowerCase() !== status) return false;
      if (source && !j.source.toLowerCase().includes(source)) return false;
      return true;
    });

    return {
      items: filtered.slice(offset, offset + limit).map((j) => this.toAdminJobDto(j)),
      totalCount: filtered.length,
    };
  }

  retryAdminJob(id: string): AdminJobDto | null {
    const job = this.jobs.find((j) => j.id === id);
    if (!job) return null;
    const now = new Date().toISOString();
    job.status = 'Completed';
    job.errorMessage = null;
    job.completedAtUtc = now;
    job.heartbeatAtUtc = now;
    this.jobRetries.set(job.id, (this.jobRetries.get(job.id) ?? 0) + 1);
    return this.toAdminJobDto(job);
  }

  private toAdminJobDto(job: IngestionJobSummary): AdminJobDto {
    return {
      id: job.id,
      source: job.source,
      kind: job.kind,
      status: job.status,
      retryCount: this.jobRetries.get(job.id) ?? 0,
      discovered: job.discovered,
      processed: job.processed,
      failed: job.failed,
      errorMessage: job.errorMessage,
      requestedAtUtc: job.requestedAtUtc,
      completedAtUtc: job.completedAtUtc,
    };
  }

  listAdminFormats(): AdminFormatDto[] {
    return this.admin.formats;
  }

  upsertAdminFormat(name: string, req: UpsertAdminFormatRequest): AdminFormatDto {
    const next: AdminFormatDto = { name, ...req };
    const idx = this.admin.formats.findIndex((f) => f.name === name);
    if (idx >= 0) this.admin.formats[idx] = next;
    else this.admin.formats.push(next);
    return next;
  }

  listAdminDocumentTypes(): AdminDocumentTypeDto[] {
    return this.admin.documentTypes;
  }

  upsertAdminDocumentType(name: string, req: UpsertAdminDocumentTypeRequest): AdminDocumentTypeDto {
    const next: AdminDocumentTypeDto = { name, ...req };
    const idx = this.admin.documentTypes.findIndex((d) => d.name === name);
    if (idx >= 0) this.admin.documentTypes[idx] = next;
    else this.admin.documentTypes.push(next);
    return next;
  }

  listAdminTemplates(): AdminTemplateDto[] {
    return this.admin.templates;
  }

  upsertAdminTemplate(id: string, req: UpsertAdminTemplateRequest): AdminTemplateDto {
    const next: AdminTemplateDto = { id, ...req };
    const idx = this.admin.templates.findIndex((t) => t.id === id);
    if (idx >= 0) this.admin.templates[idx] = next;
    else this.admin.templates.push(next);
    return next;
  }

  listAdminIndexProfiles(): AdminIndexProfileDto[] {
    return this.admin.indexProfiles;
  }

  upsertAdminIndexProfile(name: string, req: UpsertAdminIndexProfileRequest): AdminIndexProfileDto {
    const next: AdminIndexProfileDto = { name, ...req };
    const idx = this.admin.indexProfiles.findIndex((p) => p.name === name);
    if (idx >= 0) this.admin.indexProfiles[idx] = next;
    else this.admin.indexProfiles.push(next);
    return next;
  }

  bindAdminProfileProviders(name: string, req: AdminIndexProfileProvidersRequest): AdminIndexProfileDto | null {
    const profile = this.admin.indexProfiles.find((p) => p.name === name);
    if (!profile) return null;
    Object.assign(profile, req);
    return profile;
  }

  listAdminAiProviders() {
    return this.admin.aiProviders;
  }

  upsertAdminAiProvider(id: string, req: UpsertAdminAiProviderRequest) {
    const next = { id, ...req, hasSecret: Boolean(req.secretRef) };
    const idx = this.admin.aiProviders.findIndex((p) => p.id === id);
    if (idx >= 0) this.admin.aiProviders[idx] = next;
    else this.admin.aiProviders.push(next);
    return next;
  }

  testAdminAiProviderConnection(id: string): AdminAiProviderTestConnectionResult {
    const provider = this.admin.aiProviders.find((p) => p.id === id);
    return {
      status: 'ok',
      latencyMs: 42,
      model: provider?.model ?? 'llama3.2:3b',
      dimensions: provider?.embeddingDimensions ?? null,
      errorCode: null,
    };
  }

  getAdminSettings(): AdminSettingsDto {
    return this.admin.settings;
  }

  updateAdminSettings(req: AdminSettingsDto): AdminSettingsDto {
    Object.assign(this.admin.settings, req);
    return this.admin.settings;
  }

  // --- Helpers ---

  private buildDemoChatReply(conversationId: string, message: string, filter?: ChatFilterOptions) {
    const startsWithReadOnlyLead =
      /^\s*(?:list|show|get|find|search|fetch|display|check|view|summarize|explain|describe|compare|count|tell|what|which|who|where|when|why|how|is|are|was|were|has|have|do|does|did|any)\b/i.test(
        message,
      );
    const hasWriteVerb =
      !startsWithReadOnlyLead &&
      /\b(?:create|draft|submit|file|raise|update|modify|edit|close|assign|schedule|set|mark)\b|\bopen\s+(?:(?:a|an|the|new|this)\b|(?:work\s*order|change\s*request|wo-\d+|cr-\d+|cr)\b(?!s))|\bchange\b(?!\s+requests?\b)/i.test(
        message,
      );
    const hasWorkOrderTarget = /\bwork\s*order\b|\bwo-\d+\b/i.test(message);
    const hasChangeRequestTarget = /\bchange\s*request\b|\bcr-\d+\b|\bcr\b/i.test(message);
    const wantsWorkOrder = hasWriteVerb && hasWorkOrderTarget;
    const wantsChangeRequest = hasWriteVerb && hasChangeRequestTarget;
    const wantsWriteTool = wantsWorkOrder || wantsChangeRequest;

    const normalizedScopes = normalizeScopes(filter?.scopes);
    const activeScopes = normalizedScopes.join(', ');
    const includeAll = normalizedScopes.includes('auto');
    const includeDocs = includeAll || normalizedScopes.includes('docs');
    const includeCode = includeAll || normalizedScopes.includes('code');
    const includeApi = includeAll || normalizedScopes.includes('api_specs');
    const requestedDocType = (filter?.documentType ?? '').trim().toLowerCase();
    const requestedSource = (filter?.source ?? '').trim().toLowerCase();

    const docCandidate: CitationEventDto = {
      chunkId: 'chunk-dwg-101-1',
      documentId: 'doc-dwg-101',
      title: 'Drawing 1234-ME-DWG-001 — Pump Skid P-101 General Arrangement',
      docNumber: '1234-ME-DWG-001',
      revision: 'B',
      clause: 'Title Block',
      page: 1,
      quoteSnippet: 'Discharge nozzle N2 rotated 90° clockwise; suction flange upgraded to ASTM A182 F316L.',
      indexProfile: 'docs',
    };
    const codeCandidate: CitationEventDto = {
      chunkId: 'chunk-code-order-pub',
      documentId: 'code-order-publisher',
      title: 'order-service/src/Orders/OrderEventPublisher.cs',
      quoteSnippet: 'return _bus.PublishAsync("orders.placed", evt, ct);',
      indexProfile: 'code',
      code: {
        repositoryName: 'order-service',
        relativePath: 'src/Orders/OrderEventPublisher.cs',
        commitSha: 'a1b2c3d4e5f6a1b2c3d4e5f6a1b2c3d4e5f6a1b2',
        startLine: 13,
        endLine: 23,
        symbolName: 'OrderEventPublisher.PublishOrderPlacedAsync',
        citation: 'order-service/src/Orders/OrderEventPublisher.cs@a1b2c3d#L13-L23',
      },
      graphSeedNodeId: DEMO_DEFAULT_GRAPH_NODE_ID,
    };
    const apiCandidate: CitationEventDto = {
      chunkId: 'chunk-api-order-events',
      documentId: 'contract-order-events',
      title: 'contracts/order-events.yaml',
      quoteSnippet: 'PUBLISH orders.placed · OrderPlaced v1 (orderId, totalAmount, currency)',
      indexProfile: 'api_specs',
      api: {
        contractId: 'contract-order-events',
        relativePath: 'contracts/order-events.yaml',
        commitSha: 'a1b2c3d4e5f6a1b2c3d4e5f6a1b2c3d4e5f6a1b2',
        operationIdentifier: 'publishOrderPlaced',
        operationKind: 'AsyncChannel',
        methodOrDirection: 'PUBLISH',
        pathOrTopic: 'orders.placed',
        citation: 'PUBLISH orders.placed · contracts/order-events.yaml',
      },
      graphSeedNodeId: DEMO_DEFAULT_GRAPH_NODE_ID,
    };

    const dwgDoc = this.getDocument('doc-dwg-101');
    const docMatchesFilters =
      includeDocs &&
      (!requestedDocType || (dwgDoc?.documentType.toLowerCase() ?? 'drawing') === requestedDocType) &&
      (!requestedSource || (dwgDoc?.source.toLowerCase() ?? 'plant-drawings') === requestedSource);

    const codeMatchesFilters =
      includeCode &&
      !requestedDocType &&
      (!requestedSource || requestedSource === 'order-service');

    const apiMatchesFilters =
      includeApi &&
      !requestedDocType &&
      (!requestedSource || requestedSource === 'order-service');

    const selectedCitations: CitationEventDto[] = [];
    if (docMatchesFilters) selectedCitations.push(docCandidate);
    if (codeMatchesFilters) selectedCitations.push(codeCandidate);
    if (apiMatchesFilters) selectedCitations.push(apiCandidate);

    if (wantsWriteTool) {
      const now = new Date().toISOString();
      const seq = ++this.nextId;
      const requesterPrincipal = `user:${DEMO_USER.subject}`;
      const woMatch = /\b(WO-\d+)\b/i.exec(message);
      const targetWorkOrder = woMatch ? woMatch[1].toUpperCase() : 'WO-410';
      const toolName = wantsWorkOrder ? 'update_work_order' : 'create_change_request';
      const approvalId = wantsWorkOrder ? `approval-wo-${seq}` : `approval-cr-${seq}`;
      const workflowRunId = `wf-run-${seq}`;
      const targetResource = wantsWorkOrder ? targetWorkOrder : 'P-101';
      const targetVersionETag = wantsWorkOrder ? '"etag-wo410-v3"' : '"etag-p101-v3"';
      const beforeState = wantsWorkOrder
        ? { workOrderId: targetWorkOrder, status: 'Open', notes: 'Pending NDT/PMI sign-off' }
        : { assetTag: 'P-101', nozzleN2Orientation: 'North (Rev A)', openChangeRequests: this.approvals.length };
      const afterArgs = wantsWorkOrder
        ? {
            workOrderId: targetWorkOrder,
            status: 'Scheduled',
            notes: message.trim().slice(0, 140) || 'Scheduled 100% RT & PMI per SP-200 Clause 4.2.',
          }
        : {
            assetTag: 'P-101',
            title: `Change Request #${seq} — Pump Skid P-101`,
            summary: message.trim().slice(0, 140) || 'Schedule Rev B nozzle alignment & 100% RT per SP-200.',
          };
      const involvedDocIds = docMatchesFilters ? ['doc-dwg-101', 'doc-spec-200'] : [];
      const freshApproval: ApprovalDetailDto = {
        id: approvalId,
        workflowRunId,
        toolName,
        targetResource,
        targetVersionETag,
        beforeStateJson: JSON.stringify(beforeState, null, 2),
        afterStateJson: JSON.stringify(afterArgs, null, 2),
        finalValidatedArgsJson: JSON.stringify(afterArgs),
        editedArgsJson: null,
        involvedDocumentIds: involvedDocIds,
        status: 'Pending',
        requesterPrincipal,
        approverPrincipal: null,
        executorPrincipal: null,
        idempotencyKey: `idem-${approvalId}`,
        payloadHash: `sha256:${approvalId}-v1`,
        executionIntentRecordedAtUtc: null,
        expiresAtUtc: '2027-12-31T23:59:59Z',
        createdAtUtc: now,
        decidedAtUtc: null,
        executedAtUtc: null,
        decisionNote: null,
        rowVersion: 1,
        // Disabled for self-drafted interactive demo items so a single visitor can test approval end-to-end.
        separationOfDutiesEnforced: false,
      };
      const freshWorkflow: WorkflowRunDto = {
        id: workflowRunId,
        conversationId,
        requesterPrincipal,
        involvedDocumentIds: involvedDocIds,
        status: 'WaitingForApproval',
        steps: [
          {
            id: `step-${seq}-1`,
            ordinal: 1,
            stepName: `Compute Action Diff (${toolName})`,
            status: 'Completed',
            summaryJson: JSON.stringify({ targetResource, approvalId }),
            createdAtUtc: now,
          },
          {
            id: `step-${seq}-2`,
            ordinal: 2,
            stepName: 'Await Human Approver Decision',
            status: 'WaitingForApproval',
            summaryJson: JSON.stringify({ approvalId, separationOfDutiesEnforced: false }),
            createdAtUtc: now,
          },
        ],
        createdAtUtc: now,
        updatedAtUtc: now,
      };
      this.approvals.unshift(freshApproval);
      this.workflows[workflowRunId] = freshWorkflow;
      this.appendAudit('ApprovalRequested', `approval:${approvalId}`, {
        tool: freshApproval.toolName,
        target: freshApproval.targetResource,
      });

      const writeCitations = selectedCitations.slice(0, 1);
      const citationNote =
        writeCitations.length > 0 ? ` grounded in \`${writeCitations[0].title}\` [1]` : ` (scopes: \`${activeScopes}\`)`;
      const actionLabel = wantsWorkOrder
        ? `**Work Order update** draft (\`${approvalId}\`) for **${targetWorkOrder}**`
        : `**Change Request** draft (\`${approvalId}\`) for **Pump Skid P-101**`;

      return {
        toolCalls: [
          {
            toolName: wantsWorkOrder ? 'get_work_order' : 'get_asset_details',
            summary: wantsWorkOrder
              ? `Fetched ${targetWorkOrder} (${targetVersionETag})`
              : 'Fetched Pump Skid P-101 (etag-p101-v3)',
            status: 'Succeeded',
          },
          { toolName, summary: `Staged write diff (${approvalId}) awaiting human approval`, status: 'PendingApproval' },
        ],
        text: `I prepared a fresh human-in-the-loop ${actionLabel}${citationNote}. Review the before/after diff below and approve, edit, or reject it directly in this card (separation of duties is relaxed for self-drafted static demo items).`,
        citations: writeCitations,
        approvalRequired: {
          approvalId: freshApproval.id,
          workflowRunId: freshApproval.workflowRunId,
          toolName: freshApproval.toolName,
          targetResource: freshApproval.targetResource,
          targetVersionETag: freshApproval.targetVersionETag,
          beforeStateJson: freshApproval.beforeStateJson,
          afterStateJson: freshApproval.afterStateJson,
          expiresAtUtc: freshApproval.expiresAtUtc,
          status: freshApproval.status,
        },
      };
    }

    if (selectedCitations.length === 0) {
      return {
        toolCalls: [
          { toolName: 'hybrid_search', summary: `Searched scopes [${activeScopes}] (0 matches)`, status: 'Succeeded' },
        ],
        text: `No matching items were found in the synthetic demo knowledge base for the active filters (scopes: \`${activeScopes}\`${requestedDocType ? `, type: \`${filter?.documentType}\`` : ''}${requestedSource ? `, source: \`${filter?.source}\`` : ''}). Clear or broaden the filters and try again.`,
        citations: [],
        approvalRequired: null,
      };
    }

    const lines: string[] = [
      `Based on Hemou's in-browser synthetic knowledge base (scopes: \`${activeScopes}\`):`,
      '',
    ];

    selectedCitations.forEach((cit, idx) => {
      const n = idx + 1;
      if (cit.indexProfile === 'docs') {
        lines.push(
          `- **Engineering Docs:** Drawing \`1234-ME-DWG-001\` (Rev B) covers **Pump Skid P-101** with nozzle \`N2\` rotated 90° and a \`316L\` suction flange [${n}].`,
        );
      } else if (cit.indexProfile === 'code') {
        lines.push(
          `- **Source Code:** \`OrderEventPublisher.PublishOrderPlacedAsync\` in \`order-service\` publishes \`OrderPlaced\` onto \`orders.placed\` [${n}].`,
        );
      } else if (cit.indexProfile === 'api_specs') {
        lines.push(
          `- **API Contracts:** AsyncAPI channel \`orders.placed\` in \`contracts/order-events.yaml\` declares the \`OrderPlaced\` payload schema [${n}].`,
        );
      }
    });

    lines.push(
      '',
      `*Tip: Try asking **"Create a change request for Pump Skid P-101"** to test an interactive HITL approval card, or click any citation chip below.*`,
    );

    return {
      toolCalls: [
        { toolName: 'hybrid_search', summary: `Searched scopes [${activeScopes}]`, status: 'Succeeded' },
      ],
      text: lines.join('\n'),
      citations: selectedCitations,
      approvalRequired: null,
    };
  }

  private buildMinimalPdfBytes(title: string, lines: string[]): Uint8Array<ArrayBuffer> {
    const sanitize = (input: string) =>
      input
        .replace(/[^\x20-\x7E]/g, ' ')
        .replace(/\\/g, '\\\\')
        .replace(/\(/g, '\\(')
        .replace(/\)/g, '\\)')
        .slice(0, 90);

    const streamOps: string[] = [
      'BT',
      '/F1 14 Tf',
      '50 740 Td',
      `(${sanitize(title)}) Tj`,
      '/F1 10 Tf',
      '0 -24 Td',
    ];
    for (const line of lines) {
      streamOps.push(`(${sanitize(line)}) Tj`, '0 -16 Td');
    }
    streamOps.push('ET');
    const contentStream = streamOps.join('\n');

    const objects = [
      '1 0 obj\n<< /Type /Catalog /Pages 2 0 R >>\nendobj\n',
      '2 0 obj\n<< /Type /Pages /Kids [3 0 R] /Count 1 >>\nendobj\n',
      '3 0 obj\n<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Resources << /Font << /F1 4 0 R >> >> /Contents 5 0 R >>\nendobj\n',
      '4 0 obj\n<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>\nendobj\n',
      `5 0 obj\n<< /Length ${contentStream.length} >>\nstream\n${contentStream}\nendstream\nendobj\n`,
    ];

    let pdf = '%PDF-1.4\n';
    const offsets: number[] = [0];
    for (const obj of objects) {
      offsets.push(pdf.length);
      pdf += obj;
    }

    const xrefStart = pdf.length;
    pdf += `xref\n0 ${objects.length + 1}\n0000000000 65535 f \n`;
    for (let i = 1; i < offsets.length; i++) {
      pdf += `${String(offsets[i]).padStart(10, '0')} 00000 n \n`;
    }
    pdf += `trailer\n<< /Size ${objects.length + 1} /Root 1 0 R >>\nstartxref\n${xrefStart}\n%%EOF\n`;

    const buffer = new ArrayBuffer(pdf.length);
    const bytes = new Uint8Array(buffer);
    for (let i = 0; i < pdf.length; i++) {
      bytes[i] = pdf.charCodeAt(i) & 0xff;
    }
    return bytes;
  }

  private emitApprovalEvent(approval: ApprovalDetailDto, occurredAtUtc: string): void {
    const evt: ApprovalStatusChangedEvent = {
      eventId: `evt-demo-${++this.nextId}`,
      approvalId: approval.id,
      workflowRunId: approval.workflowRunId,
      toolName: approval.toolName,
      targetResource: approval.targetResource,
      status: approval.status,
      requesterPrincipal: approval.requesterPrincipal,
      involvedDocumentIds: approval.involvedDocumentIds,
      occurredAtUtc,
    };
    for (const listener of this.approvalListeners) {
      listener(evt);
    }
  }

  private appendAudit(actionType: string, resourceId: string, payload: Record<string, unknown>): void {
    const prev = this.auditEntries[this.auditEntries.length - 1];
    const seq = (prev?.sequenceNumber ?? 0) + 1;
    this.auditEntries.push({
      sequenceNumber: seq,
      id: `audit-${String(seq).padStart(4, '0')}`,
      occurredAtUtc: new Date().toISOString(),
      actorPrincipal: `user:${DEMO_USER.subject}`,
      actionType,
      correlationId: `trace-demo-${seq}`,
      resourceId,
      payloadDigest: `sha256:demo-payload-${seq}`,
      prevHash: prev?.entryHash ?? 'GENESIS',
      entryHash: `sha256:demo-entry-${seq}`,
      chainVersion: 1,
      payloadJson: JSON.stringify(payload),
    });
  }

  private getPersonalDataKeys(doc: DocumentDetail): Set<string> {
    const personalDataKeys = new Set<string>();
    const docTypeSchema = this.admin.documentTypes.find(
      (dt) => dt.name.toLowerCase() === doc.documentType.toLowerCase(),
    );
    for (const schemaField of docTypeSchema?.fields ?? []) {
      if (schemaField.isPersonalData) {
        personalDataKeys.add(schemaField.name.toLowerCase());
      }
    }
    for (const extractedField of doc.extractedFields) {
      if (extractedField.isPersonalData) {
        personalDataKeys.add(extractedField.fieldName.toLowerCase());
      }
    }
    return personalDataKeys;
  }

  private redactJsonMatchingSubject(
    raw: string,
    normalizedTarget: string,
  ): { value: string; changed: boolean } {
    try {
      const parsed: unknown = JSON.parse(raw);
      let changed = false;
      const walk = (node: unknown): unknown => {
        if (typeof node === 'string') {
          if (node.toLowerCase().includes(normalizedTarget)) {
            changed = true;
            return '[redacted]';
          }
          return node;
        }
        if (Array.isArray(node)) {
          return node.map((item) => walk(item));
        }
        if (node !== null && typeof node === 'object') {
          const next: Record<string, unknown> = {};
          for (const [k, v] of Object.entries(node as Record<string, unknown>)) {
            next[k] = walk(v);
          }
          return next;
        }
        return node;
      };
      const redacted = walk(parsed);
      if (!changed) {
        return { value: raw, changed: false };
      }
      return { value: JSON.stringify(redacted, null, raw.includes('\n') ? 2 : undefined), changed: true };
    } catch {
      if (raw.toLowerCase().includes(normalizedTarget)) {
        return { value: '[redacted]', changed: true };
      }
      return { value: raw, changed: false };
    }
  }

  private escapeCsv(value: string): string {
    const neutralized =
      value.length > 0 && ['=', '+', '-', '@', '\t', '\r'].includes(value[0])
        ? `'${value}`
        : value;

    if (
      neutralized.includes(',') ||
      neutralized.includes('"') ||
      neutralized.includes('\n') ||
      neutralized.includes('\r')
    ) {
      return `"${neutralized.replace(/"/g, '""')}"`;
    }

    return neutralized;
  }

  private delay(ms: number, signal?: AbortSignal): Promise<void> {
    return new Promise((resolve) => {
      const timer = setTimeout(resolve, ms);
      signal?.addEventListener(
        'abort',
        () => {
          clearTimeout(timer);
          resolve();
        },
        { once: true },
      );
    });
  }
}
