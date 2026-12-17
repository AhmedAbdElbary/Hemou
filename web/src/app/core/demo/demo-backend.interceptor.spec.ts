import { HttpClient, provideHttpClient, withInterceptors } from '@angular/common/http';
import { TestBed } from '@angular/core/testing';
import { firstValueFrom } from 'rxjs';
import { describe, expect, it } from 'vitest';
import { ApprovalDetailDto, DecideApprovalOutcomeDto } from '../approvals/approval.models';
import { AuditVerificationDto } from '../audit/audit.service';
import { ChatStreamEvent } from '../chat/chat-stream-event';
import { ApiContractPageDto } from '../contracts/contracts.models';
import { GraphImpactResultDto } from '../graph/graph.models';
import { DocumentSummary, PagedResult } from '../knowledge/knowledge.models';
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

  it('serves synthetic documents, contracts, graph impact, and valid audit chain over HttpClient', async () => {
    const docs = await firstValueFrom(
      http.get<PagedResult<DocumentSummary>>('/api/knowledge/documents?page=1&pageSize=20&documentType=Drawing'),
    );
    expect(docs.items.length).toBeGreaterThan(0);
    expect(docs.items[0].title).toContain('1234-ME-DWG-001');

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

    const verify = await firstValueFrom(http.get<AuditVerificationDto>('/api/audit/verify'));
    expect(verify.status).toBe('Valid');
  });

  it('updates approval state and emits live realtime event when approving a pending request', async () => {
    const emitted: string[] = [];
    const unsubscribe = state.subscribeApprovalEvents((evt) => emitted.push(`${evt.approvalId}:${evt.status}`));

    const before = await firstValueFrom(http.get<ApprovalDetailDto>('/api/approvals/approval-cr-502'));
    expect(before.status).toBe('Pending');

    const outcome = await firstValueFrom(
      http.post<DecideApprovalOutcomeDto>('/api/approvals/approval-cr-502/decision', {
        action: 0,
        expectedRowVersion: before.rowVersion,
        expectedPayloadHash: before.payloadHash,
        decisionNote: 'Approved in demo test',
      }),
    );
    expect(outcome.approval.status).toBe('Executed');
    expect(emitted).toContain('approval-cr-502:Executed');
    unsubscribe();
  });

  it('streams cited chat responses and stages an interactive HITL approval card for write prompts', async () => {
    const events: ChatStreamEvent[] = [];
    for await (const evt of state.streamChat('', 'Create a change request for Pump Skid P-101')) {
      events.push(evt);
    }

    expect(events.some((e) => e.type === 'tool_call')).toBe(true);
    expect(events.some((e) => e.type === 'delta' && Boolean(e.content))).toBe(true);
    expect(events.some((e) => e.type === 'citation' && e.citation?.documentId === 'doc-dwg-101')).toBe(true);
    expect(events.some((e) => e.type === 'approval_required' && e.approvalRequired?.approvalId === 'approval-cr-502')).toBe(true);
    expect(events[events.length - 1]?.type).toBe('done');
  });
});
