import { HttpClient, provideHttpClient, withInterceptors } from '@angular/common/http';
import { TestBed } from '@angular/core/testing';
import { firstValueFrom } from 'rxjs';
import { describe, expect, it } from 'vitest';
import { AdminJobsResponse } from '../../features/admin/admin.models';
import { DataSubjectRequestResponse } from '../../features/privacy/data-subject-requests.models';
import { ApprovalDetailDto, DecideApprovalOutcomeDto } from '../approvals/approval.models';
import { AuditEntryDto, AuditVerificationDto } from '../audit/audit.service';
import { ChatStreamEvent } from '../chat/chat-stream-event';
import { CodeSnapshotDto, CodeSymbolDto } from '../code/code.models';
import { ApiContractPageDto } from '../contracts/contracts.models';
import { GraphImpactResultDto } from '../graph/graph.models';
import { DocumentDetail, DocumentSummary, PagedResult, ReviewItemDto } from '../knowledge/knowledge.models';
import { demoBackendInterceptor } from './demo-backend.interceptor';
import { DEMO_DEFAULT_GRAPH_NODE_ID } from './demo-data';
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

    // Uploaded file retains its original bytes on download
    const form = new FormData();
    form.append('file', new File(['# Real Uploaded Spec\nPump P-101'], 'real-spec.md', { type: 'text/markdown' }));
    const uploadRes = await firstValueFrom(
      http.post<{ documentId: string }>('/api/ingestion/uploads', form),
    );
    const downloadedUpload = await firstValueFrom(
      http.get(`/api/knowledge/documents/${uploadRes.documentId}/download`, { responseType: 'blob' }),
    );
    expect(await downloadedUpload.text()).toBe('# Real Uploaded Spec\nPump P-101');
  });
});
