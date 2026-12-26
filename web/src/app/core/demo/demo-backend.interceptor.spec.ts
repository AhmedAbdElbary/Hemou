import { HttpClient, provideHttpClient, withInterceptors } from '@angular/common/http';
import { TestBed } from '@angular/core/testing';
import { firstValueFrom } from 'rxjs';
import { beforeEach, describe, expect, it } from 'vitest';
import { AdminJobDto, AdminJobsResponse } from '../../features/admin/admin.models';
import { DataSubjectRequestResponse } from '../../features/privacy/data-subject-requests.models';
import { ApprovalDetailDto, DecideApprovalOutcomeDto, WorkflowRunDto } from '../approvals/approval.models';
import { AuditEntryDto, AuditVerificationDto } from '../audit/audit.service';
import { AuthService } from '../auth/auth.service';
import { ChatStreamEvent } from '../chat/chat-stream-event';
import { ConversationSummaryDto, DocumentPreviewDto } from '../chat/conversation.service';
import { CodeSnapshotDto, CodeSymbolDto } from '../code/code.models';
import { ApiContractPageDto } from '../contracts/contracts.models';
import { GraphImpactResultDto, GraphNodeSummaryDto } from '../graph/graph.models';
import { DocumentDetail, DocumentSummary, PagedResult, ReviewItemDto } from '../knowledge/knowledge.models';
import { demoBackendInterceptor } from './demo-backend.interceptor';
import { DEMO_DEFAULT_GRAPH_NODE_ID } from './demo-data';
import { getDemoProviders } from './demo-runtime.pages';
import { DemoStateService } from './demo-state.service';

describe('demoBackendInterceptor & DemoStateService', () => {
  let http: HttpClient;
  let state: DemoStateService;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(withInterceptors([demoBackendInterceptor]))],
    });
    http = TestBed.inject(HttpClient);
    state = TestBed.inject(DemoStateService);
  });

  it('serves synthetic documents, level filters, valid PDFs, contracts, graph impact, YAML snapshot, and audit chain', async () => {
    const docs = await firstValueFrom(
      http.get<PagedResult<DocumentSummary>>(
        '/api/knowledge/documents?page=1&pageSize=20&documentType=Drawing&level=L2Indexed',
      ),
    );
    expect(docs.items.length).toBeGreaterThan(0);
    expect(docs.items[0].title).toContain('1234-ME-DWG-001');
    expect(docs.items[0].level).toBe('L2Indexed');

    const l0Docs = await firstValueFrom(
      http.get<PagedResult<DocumentSummary>>('/api/knowledge/documents?page=1&pageSize=20&level=L0Stored'),
    );
    expect(l0Docs.items).toHaveLength(0);

    const pdfBlob = await firstValueFrom(
      http.get('/api/knowledge/documents/doc-dwg-101/download', { responseType: 'blob' }),
    );
    expect(pdfBlob.type).toBe('application/pdf');
    const pdfHeader = new TextDecoder().decode(new Uint8Array(await pdfBlob.arrayBuffer()).slice(0, 8));
    expect(pdfHeader).toContain('%PDF-1.4');

    const contracts = await firstValueFrom(http.get<ApiContractPageDto>('/api/contracts?page=1&pageSize=20'));
    expect(contracts.items.map((c) => c.contractKind)).toEqual(
      expect.arrayContaining(['OpenApi', 'AsyncApi', 'Protobuf']),
    );

    const impact = await firstValueFrom(
      http.get<GraphImpactResultDto>(`/api/graph/nodes/${DEMO_DEFAULT_GRAPH_NODE_ID}/impact?direction=both&depth=2`),
    );
    expect(impact.nodes.map((n) => n.displayName)).toEqual(
      expect.arrayContaining(['order-service', 'OrderPlaced', 'billing-service', 'notification-worker']),
    );
    expect(impact.edges.length).toBeGreaterThan(0);

    const yamlSnapshot = await firstValueFrom(
      http.get<CodeSnapshotDto>(
        '/api/code/snapshots/order-service/a1b2c3d4e5f6a1b2c3d4e5f6a1b2c3d4e5f6a1b2/contracts/order-api.yaml',
      ),
    );
    expect(yamlSnapshot.language).toBe('yaml');
    expect(yamlSnapshot.content).toContain('/api/v1/orders');

    const verify = await firstValueFrom(http.get<AuditVerificationDto>('/api/audit/verify'));
    expect(verify.status).toBe('Valid');
  });

  it('clones responses, supports Edit & Approve ReconfirmationRequired, and creates fresh approvals per write prompt', async () => {
    const emitted: string[] = [];
    const unsubscribe = state.subscribeApprovalEvents((evt) => emitted.push(`${evt.approvalId}:${evt.status}`));

    const before = await firstValueFrom(http.get<ApprovalDetailDto>('/api/approvals/approval-cr-502'));
    expect(before.status).toBe('Pending');

    // Edit and Approve -> ReconfirmationRequired with cloned response (original object stays immutable)
    const editedArgs = JSON.stringify({ assetTag: 'P-101', title: 'Edited Title', summary: 'Edited summary' });
    const edited = await firstValueFrom(
      http.post<DecideApprovalOutcomeDto>('/api/approvals/approval-cr-502/decision', {
        action: 1,
        expectedRowVersion: before.rowVersion,
        expectedPayloadHash: before.payloadHash,
        editedArgsJson: editedArgs,
        decisionNote: 'Adjusted title',
      }),
    );
    expect(edited.approval.status).toBe('ReconfirmationRequired');
    expect(before.status).toBe('Pending');
    expect(before).not.toBe(edited.approval);

    // Confirm -> Executed
    const confirmed = await firstValueFrom(
      http.post<DecideApprovalOutcomeDto>('/api/approvals/approval-cr-502/decision', {
        action: 2,
        expectedRowVersion: edited.approval.rowVersion,
        expectedPayloadHash: edited.approval.payloadHash,
      }),
    );
    expect(confirmed.approval.status).toBe('Executed');
    expect(emitted).toContain('approval-cr-502:ReconfirmationRequired');
    expect(emitted).toContain('approval-cr-502:Executed');
    unsubscribe();

    // New write prompt creates a fresh Pending approval instead of reusing the Executed one
    const events: ChatStreamEvent[] = [];
    for await (const evt of state.streamChat('', 'Create a change request for Pump Skid P-101')) {
      events.push(evt);
    }
    const approvalEvt = events.find((e) => e.type === 'approval_required')?.approvalRequired;
    expect(approvalEvt).toBeDefined();
    expect(approvalEvt?.status).toBe('Pending');
    expect(approvalEvt?.approvalId).not.toBe('approval-cr-502');
  });

  it('enforces chat scopes, review decision statuses & extracted field updates, and code/audit/DSR/admin-job filters', async () => {
    // Chat scope isolation: code-only emits only code citations
    const codeEvents: ChatStreamEvent[] = [];
    for await (const evt of state.streamChat('', 'How is OrderPlaced published?', undefined, { scopes: ['code'] })) {
      codeEvents.push(evt);
    }
    const codeCitations = codeEvents.filter((e) => e.type === 'citation').map((e) => e.citation!);
    expect(codeCitations).toHaveLength(1);
    expect(codeCitations[0].indexProfile).toBe('code');

    // Review correction maps status to Corrected and updates extractedFields provenance
    const corrected = await firstValueFrom(
      http.post<ReviewItemDto>('/api/review/items/rev-item-cert-001/decision', {
        decision: 1,
        fieldName: 'expiry_date',
        correctedValue: '2027-06-30',
        decisionNote: 'Verified cert stamp',
      }),
    );
    expect(corrected.status).toBe('Corrected');
    const certDetail = await firstValueFrom(http.get<DocumentDetail>('/api/knowledge/documents/doc-cert-001'));
    const expField = certDetail.extractedFields.find((f) => f.fieldName === 'expiry_date');
    expect(expField?.value).toBe('2027-06-30');
    expect(expField?.isHumanCorrected).toBe(true);

    // Code language filter
    const csSymbols = await firstValueFrom(http.get<CodeSymbolDto[]>('/api/code/symbols?language=csharp'));
    expect(csSymbols.length).toBeGreaterThan(0);
    const pySymbols = await firstValueFrom(http.get<CodeSymbolDto[]>('/api/code/symbols?language=python'));
    expect(pySymbols).toHaveLength(0);

    // Audit tool filter & filtered export
    const filteredAudit = await firstValueFrom(http.get<AuditEntryDto[]>('/api/audit?tool=update_work_order'));
    expect(filteredAudit).toHaveLength(1);
    const exportedJsonBlob = await firstValueFrom(
      http.get('/api/audit/export?format=json&tool=update_work_order', { responseType: 'blob' }),
    );
    const exportedEntries = JSON.parse(await exportedJsonBlob.text()) as AuditEntryDto[];
    expect(exportedEntries).toHaveLength(1);
    expect(exportedEntries[0].resourceId).toBe('approval:approval-wo-410');

    // Privacy DSR subjectId filter
    const otherDsrs = await firstValueFrom(
      http.get<DataSubjectRequestResponse[]>('/api/privacy/data-subject-requests?subjectId=other@hemou.demo'),
    );
    expect(otherDsrs).toHaveLength(0);

    // Admin jobs status & pagination filter
    const failedJobs = await firstValueFrom(
      http.get<AdminJobsResponse>('/api/admin/jobs?status=Failed&limit=50&offset=0'),
    );
    expect(failedJobs.totalCount).toBe(0);
    expect(failedJobs.items).toHaveLength(0);

    // Uploaded file retains its original bytes on download and preview, and appears in shared Admin Jobs
    const form = new FormData();
    form.append('file', new File(['# Real Uploaded Spec\nPump P-101'], 'real-spec.md', { type: 'text/markdown' }));
    const uploadRes = await firstValueFrom(
      http.post<{ documentId: string; jobId: string }>('/api/ingestion/uploads', form),
    );
    const downloadedUpload = await firstValueFrom(
      http.get(`/api/knowledge/documents/${uploadRes.documentId}/download`, { responseType: 'blob' }),
    );
    expect(await downloadedUpload.text()).toBe('# Real Uploaded Spec\nPump P-101');
    const uploadedPreview = await firstValueFrom(
      http.get<DocumentPreviewDto>(`/api/knowledge/documents/${uploadRes.documentId}/preview`),
    );
    expect(uploadedPreview.previewKind).toBe('markdown');
    expect(uploadedPreview.textContent).toBe('# Real Uploaded Spec\nPump P-101');

    const adminJobs = await firstValueFrom(
      http.get<AdminJobsResponse>('/api/admin/jobs?source=demo-uploads&limit=50&offset=0'),
    );
    expect(adminJobs.items.some((j) => j.id === uploadRes.jobId)).toBe(true);
    const retried = await firstValueFrom(
      http.post<AdminJobDto>(`/api/admin/jobs/${uploadRes.jobId}/retry`, {}),
    );
    expect(retried.retryCount).toBe(1);
  });

  it('bootstraps AuthService in demo mode without provideAuth or OidcSecurityService', async () => {
    TestBed.resetTestingModule();
    TestBed.configureTestingModule({
      providers: [...getDemoProviders()],
    });

    const auth = TestBed.inject(AuthService);
    await auth.initialize();

    expect(auth.isAuthenticated()).toBe(true);
    expect(auth.displayName()).toBe('Alex Rivera (Demo)');
    expect(auth.roles()).toEqual(['Reader', 'Engineer', 'DocumentController', 'Approver', 'Admin']);
    expect(await auth.getValidAccessToken()).toBe('demo-static-token');
  });

  it('aligns code/graph line ranges, throws AbortError on stop, sorts docs, isolates graph directions, applies DSR delete, and filters chat branches', async () => {
    // 1. All symbol and graph edge evidence line ranges fit within their target snapshot line counts
    const symbols = await firstValueFrom(http.get<CodeSymbolDto[]>('/api/code/symbols'));
    for (const sym of symbols) {
      const snap = state.getCodeSnapshot(sym.repositoryName, sym.commitSha, sym.relativePath);
      expect(snap).not.toBeNull();
      expect(sym.startLine).toBeGreaterThanOrEqual(1);
      expect(sym.endLine).toBeLessThanOrEqual(snap!.lineCount);
    }

    // 2. AbortError thrown when chat stream is stopped
    const abort = new AbortController();
    abort.abort();
    await expect(async () => {
      for await (const _ of state.streamChat('', 'Hello', abort.signal)) {
        // should abort immediately
      }
    }).rejects.toMatchObject({ name: 'AbortError' });

    // 3. Document sorting before pagination
    const descDocs = await firstValueFrom(
      http.get<PagedResult<DocumentSummary>>(
        '/api/knowledge/documents?page=1&pageSize=10&sortBy=title&sortDirection=desc',
      ),
    );
    const titles = descDocs.items.map((d) => d.title);
    expect(titles).toEqual([...titles].sort((a, b) => b.localeCompare(a, undefined, { sensitivity: 'base' })));

    // 4. Unmatched graph search returns [] and direction=both traverses upstream & downstream independently (no orders_db leak)
    const noNodes = await firstValueFrom(http.get<GraphNodeSummaryDto[]>('/api/graph/nodes?q=does-not-exist-xyz'));
    expect(noNodes).toHaveLength(0);

    const bothImpact = await firstValueFrom(
      http.get<GraphImpactResultDto>(`/api/graph/nodes/${DEMO_DEFAULT_GRAPH_NODE_ID}/impact?direction=both&depth=2`),
    );
    expect(bothImpact.nodes.map((n) => n.id)).not.toContain('node-db-orders');
    expect(bothImpact.nodes.map((n) => n.id)).toEqual(
      expect.arrayContaining(['node-ep-create-order', 'node-svc-order', DEMO_DEFAULT_GRAPH_NODE_ID, 'node-svc-billing', 'node-svc-notification']),
    );

    // 5. Chat write branch and normal branch respect scopes, documentType, and source filters
    const writeCodeOnly: ChatStreamEvent[] = [];
    for await (const evt of state.streamChat('', 'Create a change request for P-101', undefined, { scopes: ['code'] })) {
      writeCodeOnly.push(evt);
    }
    const writeCitations = writeCodeOnly.filter((e) => e.type === 'citation').map((e) => e.citation!);
    expect(writeCitations.every((c) => c.indexProfile === 'code')).toBe(true);

    const unmatchedFilter: ChatStreamEvent[] = [];
    for await (const evt of state.streamChat('', 'Tell me about P-101', undefined, {
      scopes: ['docs'],
      documentType: 'Certificate',
    })) {
      unmatchedFilter.push(evt);
    }
    expect(unmatchedFilter.filter((e) => e.type === 'citation')).toHaveLength(0);

    // 6. Privacy Export includes real subject records, and Delete DSR clears conversations for subsequent exports
    const exportBefore = await firstValueFrom(
      http.post<DataSubjectRequestResponse>('/api/privacy/data-subject-requests', {
        type: 'Export',
        subjectId: null,
        reason: 'Pre-delete export',
      }),
    );
    const beforeBlob = await firstValueFrom(
      http.get(`/api/privacy/data-subject-requests/${exportBefore.id}/export`, { responseType: 'blob' }),
    );
    const beforeExportJson = JSON.parse(await beforeBlob.text()) as {
      conversations: unknown[];
      auditEntries: unknown[];
    };
    expect(beforeExportJson.conversations.length).toBeGreaterThan(0);
    expect(beforeExportJson.auditEntries.length).toBeGreaterThan(0);

    await firstValueFrom(
      http.post<DataSubjectRequestResponse>('/api/privacy/data-subject-requests', {
        type: 'Delete',
        subjectId: null,
        reason: 'Demo erasure test',
      }),
    );
    expect(await firstValueFrom(http.get<ConversationSummaryDto[]>('/api/chat/conversations'))).toHaveLength(0);

    const exportAfter = await firstValueFrom(
      http.post<DataSubjectRequestResponse>('/api/privacy/data-subject-requests', {
        type: 'Export',
        subjectId: null,
        reason: 'Post-delete export',
      }),
    );
    const afterBlob = await firstValueFrom(
      http.get(`/api/privacy/data-subject-requests/${exportAfter.id}/export`, { responseType: 'blob' }),
    );
    const afterExportJson = JSON.parse(await afterBlob.text()) as { conversations: unknown[] };
    expect(afterExportJson.conversations).toHaveLength(0);
  });

  it('rejects oversized and .docx uploads without reading bytes, skips mutations on pre-aborted chat, honors onlyOutdated & API date sort keys, and stages work order drafts for demo requester', async () => {
    // 1. Oversized upload rejected with 413 before reading arrayBuffer()
    const oversizedFile = new File(['x'], 'huge.pdf', { type: 'application/pdf' });
    Object.defineProperty(oversizedFile, 'size', { value: 60_000_000 });
    let readCalled = false;
    oversizedFile.arrayBuffer = async () => {
      readCalled = true;
      return new ArrayBuffer(0);
    };
    const oversizedForm = new FormData();
    oversizedForm.append('file', oversizedFile);
    await expect(firstValueFrom(http.post('/api/ingestion/uploads', oversizedForm))).rejects.toMatchObject({
      status: 413,
    });
    expect(readCalled).toBe(false);

    // 2. .docx upload rejected with 415
    const docxForm = new FormData();
    docxForm.append('file', new File(['PK\x03\x04'], 'spec.docx', { type: 'application/vnd.openxmlformats-officedocument.wordprocessingml.document' }));
    await expect(firstValueFrom(http.post('/api/ingestion/uploads', docxForm))).rejects.toMatchObject({
      status: 415,
    });

    // 3. Drawing bounding boxes match 612x792 generated minimal PDF
    const dwg = await firstValueFrom(http.get<DocumentDetail>('/api/knowledge/documents/doc-dwg-101'));
    const dwgNoField = dwg.extractedFields.find((f) => f.fieldName === 'drawing_number');
    expect(dwgNoField?.pageWidthPdfUnits).toBe(612);
    expect(dwgNoField?.pageHeightPdfUnits).toBe(792);
    expect(dwgNoField?.bbox?.top).toBeGreaterThan(0.85);

    // 4. Pre-aborted chat stream performs zero state mutations
    const convCountBefore = (await firstValueFrom(http.get<ConversationSummaryDto[]>('/api/chat/conversations'))).length;
    const preAborted = new AbortController();
    preAborted.abort();
    await expect(async () => {
      for await (const _ of state.streamChat('', 'Create a change request for P-101', preAborted.signal)) {
        // never runs
      }
    }).rejects.toMatchObject({ name: 'AbortError' });
    const convCountAfter = (await firstValueFrom(http.get<ConversationSummaryDto[]>('/api/chat/conversations'))).length;
    expect(convCountAfter).toBe(convCountBefore);

    // 5. API date sort keys (updatedAt / createdAt)
    const byUpdatedDesc = await firstValueFrom(
      http.get<PagedResult<DocumentSummary>>('/api/knowledge/documents?page=1&pageSize=10&sortBy=updatedAt&sortDirection=desc'),
    );
    const updatedTimes = byUpdatedDesc.items.map((d) => d.updatedAtUtc);
    expect(updatedTimes).toEqual([...updatedTimes].sort((a, b) => b.localeCompare(a)));

    // 6. Reprocess honors onlyOutdated
    const noOutdated = await firstValueFrom(
      http.post<{ queuedJobIds: string[] }>('/api/admin/reprocess', { source: null, onlyOutdated: true }),
    );
    expect(noOutdated.queuedJobIds).toHaveLength(0);
    const forcedSource = await firstValueFrom(
      http.post<{ queuedJobIds: string[] }>('/api/admin/reprocess', { source: 'plant-drawings', onlyOutdated: true }),
    );
    expect(forcedSource.queuedJobIds).toHaveLength(1);

    // 7. Read-only questions mentioning WO-410 or change request do NOT stage approvals; imperative write prompts DO
    for (const readOnlyPrompt of ['What is the status of WO-410?', 'Which change request applies?']) {
      const roEvents: ChatStreamEvent[] = [];
      for await (const evt of state.streamChat('', readOnlyPrompt)) {
        roEvents.push(evt);
      }
      expect(roEvents.some((e) => e.type === 'approval_required')).toBe(false);
    }

    const woEvents: ChatStreamEvent[] = [];
    for await (const evt of state.streamChat('', 'Update work order WO-777 to Scheduled')) {
      woEvents.push(evt);
    }
    const woApprovalEvt = woEvents.find((e) => e.type === 'approval_required')?.approvalRequired;
    expect(woApprovalEvt?.toolName).toBe('update_work_order');
    expect(woApprovalEvt?.targetResource).toBe('WO-777');
    const woApproval = await firstValueFrom(http.get<ApprovalDetailDto>(`/api/approvals/${woApprovalEvt!.approvalId}`));
    expect(woApproval.requesterPrincipal).toBe('user:alex.rivera@hemou.demo');
    expect(woApproval.separationOfDutiesEnforced).toBe(false);

    // 8. DSR Delete invalidates earlier cached exports, pseudonymizes workflow requesters, and redacts matching doc.metadata
    await firstValueFrom(
      http.post<ReviewItemDto>('/api/review/items/rev-item-cert-001/decision', {
        decision: 1,
        fieldName: 'inspector_name',
        correctedValue: 'alex.rivera@hemou.demo',
        decisionNote: 'Set inspector to demo user',
      }),
    );
    const cachedExport = await firstValueFrom(
      http.post<DataSubjectRequestResponse>('/api/privacy/data-subject-requests', {
        type: 'Export',
        subjectId: null,
        reason: 'Before delete',
      }),
    );
    await firstValueFrom(
      http.post<DataSubjectRequestResponse>('/api/privacy/data-subject-requests', {
        type: 'Delete',
        subjectId: null,
        reason: 'Erase demo user data',
      }),
    );

    const redownloadedExportBlob = await firstValueFrom(
      http.get(`/api/privacy/data-subject-requests/${cachedExport.id}/export`, { responseType: 'blob' }),
    );
    const redownloadedExport = JSON.parse(await redownloadedExportBlob.text()) as {
      conversations: unknown[];
      approvals: unknown[];
    };
    expect(redownloadedExport.conversations).toHaveLength(0);
    expect(redownloadedExport.approvals).toHaveLength(0);

    const wfAfterDelete = await firstValueFrom(http.get<WorkflowRunDto>(`/api/workflows/${woApproval.workflowRunId}`));
    expect(wfAfterDelete.requesterPrincipal).toBe('[redacted]');

    const certAfterDelete = await firstValueFrom(http.get<DocumentDetail>('/api/knowledge/documents/doc-cert-001'));
    expect(certAfterDelete.metadata['inspector_name']).toBe('[redacted]');
    const inspectorField = certAfterDelete.extractedFields.find((f) => f.fieldName === 'inspector_name');
    expect(inspectorField?.value).toBe('[redacted]');

    // 9. DSR Delete for a non-PII token like 'P-101' does NOT overwrite non-personal metadata (asset_tag, drawing_title)
    const p101Delete = await firstValueFrom(
      http.post<DataSubjectRequestResponse>('/api/privacy/data-subject-requests', {
        type: 'Delete',
        subjectId: 'P-101',
        reason: 'Verify non-PII metadata preservation',
      }),
    );
    const dwgAfterP101Delete = await firstValueFrom(http.get<DocumentDetail>('/api/knowledge/documents/doc-dwg-101'));
    expect(dwgAfterP101Delete.metadata['asset_tag']).toBe('P-101');
    expect(dwgAfterP101Delete.metadata['drawing_title']).toContain('Pump Skid P-101');
    const p101Audit = (await firstValueFrom(http.get<AuditEntryDto[]>('/api/audit'))).find(
      (e) => e.resourceId === `dsr:${p101Delete.id}`,
    );
    expect(JSON.parse(p101Audit!.payloadJson!).redactedPiiFields).toBe(0);
  });

  it('fixes DSR Export/Delete for completedSteps, metadata-only PII, workflows, reviewItems, and approval payloads', async () => {
    // Add schema-marked personal data ONLY in doc.metadata (drawn_by is isPersonalData in Drawing schema)
    const stateDoc = state.getDocument('doc-dwg-101')!;
    stateDoc.metadata['drawn_by'] = 'alex.rivera@hemou.demo';
    const drawnByExtracted = stateDoc.extractedFields.find((f) => f.fieldName === 'drawn_by')!;
    drawnByExtracted.value = 'M. Hassan';
    drawnByExtracted.normalizedValue = 'M. HASSAN';

    // Stage a pending review correction on a personal-data field matching demo user
    const certDoc = state.getDocument('doc-cert-001')!;
    certDoc.metadata['inspector_name'] = 'alex.rivera@hemou.demo';
    await firstValueFrom(
      http.post<ReviewItemDto>('/api/review/items/rev-item-cert-001/decision', {
        decision: 1,
        fieldName: 'inspector_name',
        correctedValue: 'alex.rivera@hemou.demo',
        decisionNote: 'Assigned inspector',
      }),
    );

    // Stage an approval where demo user is requester and appears in JSON payload & decisionNote
    const woEvents: ChatStreamEvent[] = [];
    for await (const evt of state.streamChat('', 'Update work order WO-888 to Scheduled for alex.rivera@hemou.demo')) {
      woEvents.push(evt);
    }
    const woApprovalId = woEvents.find((e) => e.type === 'approval_required')!.approvalRequired!.approvalId;
    const woApprovalInternal = state.getApproval(woApprovalId)!;
    woApprovalInternal.decisionNote = 'Reviewed by alex.rivera@hemou.demo';
    woApprovalInternal.editedArgsJson = JSON.stringify({ assignee: 'alex.rivera@hemou.demo', workOrderId: 'WO-888' });

    const exportDsr = await firstValueFrom(
      http.post<DataSubjectRequestResponse>('/api/privacy/data-subject-requests', {
        type: 'Export',
        subjectId: null,
        reason: 'Verify export completeness',
      }),
    );
    expect(exportDsr.completedSteps).toContain('audit_references');
    expect(exportDsr.completedSteps).not.toContain('feedback');

    const exportBlob = await firstValueFrom(
      http.get(`/api/privacy/data-subject-requests/${exportDsr.id}/export`, { responseType: 'blob' }),
    );
    const exportJson = JSON.parse(await exportBlob.text()) as {
      extractedPiiFields: Array<{ documentId: string; fieldName: string; value: string }>;
      workflows: WorkflowRunDto[];
      reviewItems: ReviewItemDto[];
    };
    expect(
      exportJson.extractedPiiFields.some(
        (f) => f.documentId === 'doc-dwg-101' && f.fieldName === 'drawn_by' && f.value === 'alex.rivera@hemou.demo',
      ),
    ).toBe(true);
    expect(exportJson.workflows.some((w) => w.id === woApprovalInternal.workflowRunId)).toBe(true);
    expect(exportJson.reviewItems.some((r) => r.id === 'rev-item-cert-001')).toBe(true);

    const deleteDsr = await firstValueFrom(
      http.post<DataSubjectRequestResponse>('/api/privacy/data-subject-requests', {
        type: 'Delete',
        subjectId: null,
        reason: 'Verify full redaction',
      }),
    );
    expect(deleteDsr.completedSteps).not.toEqual(exportDsr.completedSteps);
    expect(deleteDsr.completedSteps).toContain('review_items');

    const reviewItemsAfter = await firstValueFrom(http.get<PagedResult<ReviewItemDto>>('/api/review/items?page=1&pageSize=20'));
    const certReviewAfter = reviewItemsAfter.items.find((r) => r.id === 'rev-item-cert-001')!;
    expect(certReviewAfter.reviewer).toBe('[redacted]');
    expect(certReviewAfter.correctedValue).toBe('[redacted]');
    const dwgReviewAfter = reviewItemsAfter.items.find((r) => r.id === 'rev-item-dwg-101')!;
    expect(dwgReviewAfter.reviewer).toBe('[redacted]');

    const approvalAfterDelete = await firstValueFrom(http.get<ApprovalDetailDto>(`/api/approvals/${woApprovalId}`));
    expect(approvalAfterDelete.decisionNote).toBe('[redacted]');
    expect(approvalAfterDelete.afterStateJson).not.toContain('alex.rivera@hemou.demo');
    expect(approvalAfterDelete.finalValidatedArgsJson).not.toContain('alex.rivera@hemou.demo');
    expect(approvalAfterDelete.editedArgsJson).not.toContain('alex.rivera@hemou.demo');
    // Unrelated approval (requester user:jordan.lee, approver null) is untouched
    const unrelatedApproval = await firstValueFrom(http.get<ApprovalDetailDto>('/api/approvals/approval-cr-502'));
    expect(unrelatedApproval.requesterPrincipal).toBe('user:jordan.lee');
  });

  it('enforces approval guards, ReconfirmationRequired audit/workflow updates, and reauthorize handling', async () => {
    const pending = await firstValueFrom(http.get<ApprovalDetailDto>('/api/approvals/approval-cr-502'));
    // Terminal state guard (approval-wo-410 is Executed)
    const executed = await firstValueFrom(http.get<ApprovalDetailDto>('/api/approvals/approval-wo-410'));
    await expect(
      firstValueFrom(
        http.post(`/api/approvals/${executed.id}/decision`, {
          action: 3,
          expectedRowVersion: executed.rowVersion,
          expectedPayloadHash: executed.payloadHash,
        }),
      ),
    ).rejects.toMatchObject({ status: 409, error: { code: 'workflow.invalid_state' } });

    // Stale rowVersion / payloadHash conflict returns 409 + refreshed approval
    await expect(
      firstValueFrom(
        http.post('/api/approvals/approval-cr-502/decision', {
          action: 0,
          expectedRowVersion: pending.rowVersion + 99,
          expectedPayloadHash: pending.payloadHash,
        }),
      ),
    ).rejects.toMatchObject({
      status: 409,
      error: { code: 'workflow.stale_confirmation', approval: { id: 'approval-cr-502' } },
    });
    await expect(
      firstValueFrom(
        http.post('/api/approvals/approval-cr-502/decision', {
          action: 0,
          expectedRowVersion: pending.rowVersion,
          expectedPayloadHash: 'sha256:stale-hash',
        }),
      ),
    ).rejects.toMatchObject({
      status: 409,
      error: { code: 'workflow.stale_confirmation' },
    });

    // EditAndApprove without editedArgsJson returns 400 and does NOT execute
    await expect(
      firstValueFrom(
        http.post('/api/approvals/approval-cr-502/decision', {
          action: 1,
          expectedRowVersion: pending.rowVersion,
          expectedPayloadHash: pending.payloadHash,
          editedArgsJson: '   ',
        }),
      ),
    ).rejects.toMatchObject({ status: 400, error: { code: 'workflow.invalid_edited_args' } });
    expect((await firstValueFrom(http.get<ApprovalDetailDto>('/api/approvals/approval-cr-502'))).status).toBe('Pending');

    // Separation of duties guard blocks self-approval when enforced
    const sodTarget = state.getApproval('approval-cr-502')!;
    const originalRequester = sodTarget.requesterPrincipal;
    sodTarget.requesterPrincipal = 'user:alex.rivera@hemou.demo';
    sodTarget.separationOfDutiesEnforced = true;
    await expect(
      firstValueFrom(
        http.post('/api/approvals/approval-cr-502/decision', {
          action: 0,
          expectedRowVersion: sodTarget.rowVersion,
          expectedPayloadHash: sodTarget.payloadHash,
        }),
      ),
    ).rejects.toMatchObject({ status: 403, error: { code: 'workflow.separation_of_duties_violation' } });
    sodTarget.requesterPrincipal = originalRequester;

    // ReconfirmationRequired appends audit entry & updates matching workflow status/updatedAtUtc
    const wfBefore = await firstValueFrom(http.get<WorkflowRunDto>(`/api/workflows/${pending.workflowRunId}`));
    const reconf = await firstValueFrom(
      http.post<DecideApprovalOutcomeDto>('/api/approvals/approval-cr-502/decision', {
        action: 1,
        expectedRowVersion: pending.rowVersion,
        expectedPayloadHash: pending.payloadHash,
        editedArgsJson: JSON.stringify({ assetTag: 'P-101', title: 'Updated CR Title' }),
      }),
    );
    expect(reconf.approval.status).toBe('ReconfirmationRequired');
    expect(reconf.approval.payloadHash).not.toBe(pending.payloadHash);
    const wfAfterReconf = await firstValueFrom(http.get<WorkflowRunDto>(`/api/workflows/${pending.workflowRunId}`));
    expect(wfAfterReconf.status).toBe('WaitingForApproval');
    expect(wfAfterReconf.updatedAtUtc >= wfBefore.updatedAtUtc).toBe(true);
    expect(wfAfterReconf.steps.length).toBe(wfBefore.steps.length + 1);
    const auditAfterReconf = await firstValueFrom(http.get<AuditEntryDto[]>('/api/audit'));
    expect(
      auditAfterReconf.some(
        (e) => e.actionType === 'ToolApprovalReconfirmationRequired' && e.resourceId === 'approval:approval-cr-502',
      ),
    ).toBe(true);

    // POST /api/approvals/:id/reauthorize validation, state checks, idempotencyKey preservation, and audit
    await expect(
      firstValueFrom(http.post('/api/approvals/approval-cr-502/reauthorize', {})),
    ).rejects.toMatchObject({ status: 400 });
    await expect(
      firstValueFrom(
        http.post('/api/approvals/approval-cr-502/reauthorize', {
          expectedRowVersion: reconf.approval.rowVersion,
          expectedPayloadHash: reconf.approval.payloadHash,
        }),
      ),
    ).rejects.toMatchObject({ status: 409, error: { code: 'workflow.invalid_state' } });

    const reauthTarget = state.getApproval('approval-cr-502')!;
    const originalIdempotencyKey = reauthTarget.idempotencyKey;
    reauthTarget.status = 'AwaitingReauthorization';
    await expect(
      firstValueFrom(
        http.post('/api/approvals/approval-cr-502/reauthorize', {
          expectedRowVersion: reauthTarget.rowVersion + 1,
          expectedPayloadHash: reauthTarget.payloadHash,
        }),
      ),
    ).rejects.toMatchObject({ status: 409, error: { code: 'workflow.stale_confirmation' } });

    const reauthorized = await firstValueFrom(
      http.post<DecideApprovalOutcomeDto>('/api/approvals/approval-cr-502/reauthorize', {
        expectedRowVersion: reauthTarget.rowVersion,
        expectedPayloadHash: reauthTarget.payloadHash,
      }),
    );
    expect(reauthorized.approval.status).toBe('Executed');
    expect(reauthorized.approval.idempotencyKey).toBe(originalIdempotencyKey);
    const reauthAudit = await firstValueFrom(http.get<AuditEntryDto[]>('/api/audit'));
    expect(
      reauthAudit.some(
        (e) =>
          e.actionType === 'ToolApprovalReauthorized' &&
          e.resourceId === 'approval:approval-cr-502' &&
          e.payloadJson?.includes(originalIdempotencyKey),
      ),
    ).toBe(true);
  });

  it('tightens chat write-intent detection so read-only open queries do not stage approvals', async () => {
    const collect = async (prompt: string) => {
      const evts: ChatStreamEvent[] = [];
      for await (const evt of state.streamChat('', prompt)) {
        evts.push(evt);
      }
      return evts;
    };

    const readOnlyResults = await Promise.all(
      [
        'Is WO-410 open?',
        'List open change requests',
        'Open change requests for P-101',
        'Tell me about open change requests',
      ].map(collect),
    );
    for (const evts of readOnlyResults) {
      expect(evts.some((e) => e.type === 'approval_required')).toBe(false);
    }

    const openCrEvts = await collect('Open a change request for P-101');
    expect(openCrEvts.some((e) => e.type === 'approval_required')).toBe(true);
  });

  it('enforces review decision integrity and escapes audit CSV exports', async () => {

    // Review decision rejects already resolved items (409) and ignores correctedValue on Accept (decision === 0)
    await expect(
      firstValueFrom(
        http.post('/api/review/items/rev-item-dwg-101/decision', {
          decision: 0,
        }),
      ),
    ).rejects.toMatchObject({ status: 409, error: { code: 'ReviewItem.AlreadyResolved' } });

    const docBeforeAccept = state.getDocument('doc-dwg-101')!;
    docBeforeAccept.metadata['scale'] = '1:50';
    const internalReview = (state as unknown as { reviewItems: ReviewItemDto[] }).reviewItems.find(
      (r) => r.id === 'rev-item-dwg-101',
    )!;
    internalReview.status = 'Pending';
    const accepted = await firstValueFrom(
      http.post<ReviewItemDto>('/api/review/items/rev-item-dwg-101/decision', {
        decision: 0,
        fieldName: 'scale',
        correctedValue: '99:1',
        decisionNote: 'Accept original value',
      }),
    );
    expect(accepted.status).toBe('Accepted');
    expect(accepted.correctedValue).toBeNull();
    expect(state.getDocument('doc-dwg-101')!.metadata['scale']).toBe('1:50');

    await expect(
      firstValueFrom(http.post('/api/review/items/rev-item-dwg-101/decision', { decision: 99 })),
    ).rejects.toMatchObject({ status: 400, error: { code: 'ReviewItem.InvalidDecision' } });

    // CSV export escapes commas, quotes, newlines and neutralizes formula injection prefixes
    const auditInternals = (state as unknown as { auditEntries: AuditEntryDto[] }).auditEntries;
    auditInternals.push({
      sequenceNumber: 9999,
      id: 'audit-csv-test',
      occurredAtUtc: '2026-12-20T00:00:00Z',
      actorPrincipal: '=HYPERLINK("http://evil")',
      actionType: 'Comma,Action',
      correlationId: 'trace-csv',
      resourceId: '+line1\n"line2"',
      payloadDigest: 'sha256:csv',
      prevHash: 'sha256:prev',
      entryHash: '@SUM(A1:A2)',
      chainVersion: 1,
      payloadJson: '{}',
    });
    const csvBlob = await firstValueFrom(http.get('/api/audit/export?format=csv', { responseType: 'blob' }));
    const csvText = await csvBlob.text();
    expect(csvText).toContain(`"'=HYPERLINK(""http://evil"")"`);
    expect(csvText).toContain('"Comma,Action"');
    expect(csvText).toContain(`"'+line1\n""line2"""`);
    expect(csvText).toContain(`'@SUM(A1:A2)`);
  });

  it('returns 404/409 for missing docs, invalid DSR exports, and mismatched snapshot commits', async () => {
    await expect(
      firstValueFrom(http.get('/api/knowledge/documents/missing-doc-id/chunks')),
    ).rejects.toMatchObject({ status: 404 });
    await expect(
      firstValueFrom(http.get('/api/knowledge/documents/missing-doc-id/download', { responseType: 'blob' })),
    ).rejects.toMatchObject({ status: 404 });

    await expect(
      firstValueFrom(http.get('/api/privacy/data-subject-requests/missing-dsr-id/export', { responseType: 'blob' })),
    ).rejects.toMatchObject({ status: 404 });
    const delDsr = await firstValueFrom(
      http.post<DataSubjectRequestResponse>('/api/privacy/data-subject-requests', {
        type: 'Delete',
        subjectId: 'alex.rivera@hemou.demo',
        reason: 'export-guard-test',
      }),
    );
    await expect(
      firstValueFrom(http.get(`/api/privacy/data-subject-requests/${delDsr.id}/export`, { responseType: 'blob' })),
    ).rejects.toMatchObject({ status: 409 });

    expect(state.getCodeSnapshot('order-service', '0000000000000000000000000000000000000000', 'OrderService.csproj')).toBeNull();
  });
});
