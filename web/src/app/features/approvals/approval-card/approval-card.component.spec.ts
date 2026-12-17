import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { Subject, of, throwError } from 'rxjs';
import { describe, expect, it, vi } from 'vitest';
import { ApprovalDetailDto, ApprovalStatusChangedEvent } from '../../../core/approvals/approval.models';
import { ApprovalRealtimeService } from '../../../core/approvals/approval-realtime.service';
import { ApprovalsService } from '../../../core/approvals/approvals.service';
import { AuthService } from '../../../core/auth/auth.service';
import { ApprovalCardComponent } from './approval-card.component';

function makeDetail(overrides: Partial<ApprovalDetailDto> = {}): ApprovalDetailDto {
  return {
    id: 'apr-1',
    workflowRunId: 'wf-1',
    toolName: 'create_change_request',
    targetResource: 'P-101',
    targetVersionETag: '"v1"',
    beforeStateJson: '{}',
    afterStateJson: '{"title":"SP-200 sec 4.2"}',
    finalValidatedArgsJson: '{"assetTag":"P-101","title":"SP-200 sec 4.2","summary":"Upgrade"}',
    editedArgsJson: null,
    involvedDocumentIds: [],
    status: 'Pending',
    requesterPrincipal: 'user:engineer-1',
    approverPrincipal: null,
    executorPrincipal: null,
    idempotencyKey: 'idem-1',
    payloadHash: 'a'.repeat(64),
    executionIntentRecordedAtUtc: null,
    expiresAtUtc: new Date(Date.now() + 3600_000).toISOString(),
    createdAtUtc: new Date().toISOString(),
    decidedAtUtc: null,
    executedAtUtc: null,
    decisionNote: null,
    rowVersion: 1,
    separationOfDutiesEnforced: true,
    ...overrides,
  };
}

describe('ApprovalCardComponent', () => {
  it('hides decision buttons when current user is requester (SoD)', () => {
    const mockAuth = {
      subject: () => 'engineer-1',
      hasAnyRole: () => true,
      forceRefreshToken: vi.fn().mockResolvedValue('tok'),
    };
    const mockApprovals = {
      getDetail: vi.fn().mockReturnValue(of(makeDetail())),
      decide: vi.fn(),
      reauthorize: vi.fn(),
    };

    TestBed.configureTestingModule({
      imports: [ApprovalCardComponent],
      providers: [
        provideRouter([]),
        { provide: AuthService, useValue: mockAuth },
        { provide: ApprovalsService, useValue: mockApprovals },
      ],
    });

    const fixture = TestBed.createComponent(ApprovalCardComponent);
    fixture.componentRef.setInput('detail', makeDetail());
    fixture.detectChanges();

    const el = fixture.nativeElement as HTMLElement;
    expect(el.querySelectorAll('button').length).toBe(0);
    expect(el.textContent).toContain('Separation of duties');
  });

  it('shows Approve, Edit & Approve, Reject for non-requester Approver and transitions to Confirm on ReconfirmationRequired', () => {
    const mockAuth = {
      subject: () => 'approver-1',
      hasAnyRole: (roles: string[]) => roles.includes('Approver'),
      forceRefreshToken: vi.fn().mockResolvedValue('tok'),
    };
    const reconfirmDetail = makeDetail({
      status: 'ReconfirmationRequired',
      afterStateJson: '{"title":"SP-200 sec 4.2 (Edited)"}',
    });
    const mockApprovals = {
      getDetail: vi.fn().mockReturnValue(of(makeDetail())),
      decide: vi.fn().mockReturnValue(
        of({
          approval: reconfirmDetail,
          reconfirmationRequired: true,
          reauthorizationRequired: false,
        }),
      ),
      reauthorize: vi.fn(),
    };

    TestBed.configureTestingModule({
      imports: [ApprovalCardComponent],
      providers: [
        provideRouter([]),
        { provide: AuthService, useValue: mockAuth },
        { provide: ApprovalsService, useValue: mockApprovals },
      ],
    });

    const fixture = TestBed.createComponent(ApprovalCardComponent);
    fixture.componentRef.setInput('detail', makeDetail());
    fixture.detectChanges();

    const el = fixture.nativeElement as HTMLElement;
    const buttons = Array.from(el.querySelectorAll('button')).map((b) => b.textContent?.trim());
    expect(buttons).toContain('Approve');
    expect(buttons).toContain('Edit & Approve');
    expect(buttons).toContain('Reject');

    // Click Edit & Approve -> submit -> Confirm button appears
    const editBtn = Array.from(el.querySelectorAll('button')).find((b) => b.textContent?.includes('Edit & Approve'))!;
    editBtn.click();
    fixture.detectChanges();

    const submitBtn = Array.from(el.querySelectorAll('button')).find((b) => b.textContent?.includes('Save edit'))!;
    submitBtn.click();
    fixture.detectChanges();

    expect(mockApprovals.decide).toHaveBeenCalledWith('apr-1', 'EditAndApprove', 1, 'a'.repeat(64), expect.any(String), null);
    expect(el.textContent).toContain('ReconfirmationRequired');
    expect(Array.from(el.querySelectorAll('button')).some((b) => b.textContent?.includes('Confirm'))).toBe(true);
  });

  it('re-renders refreshed diff on 409 stale_confirmation and allows controls when separationOfDutiesEnforced is false', () => {
    const mockAuth = {
      subject: () => 'engineer-1',
      hasAnyRole: () => true,
      forceRefreshToken: vi.fn().mockResolvedValue('tok'),
    };
    const refreshed = makeDetail({
      rowVersion: 2,
      payloadHash: 'b'.repeat(64),
      status: 'ReconfirmationRequired',
      afterStateJson: '{"title":"Updated by another approver"}',
    });
    const mockApprovals = {
      getDetail: vi.fn().mockReturnValue(of(makeDetail({ separationOfDutiesEnforced: false }))),
      decide: vi.fn().mockReturnValue(
        throwError(() => ({
          status: 409,
          error: {
            detail: 'Approval request was modified since it was reviewed.',
            approval: refreshed,
          },
        })),
      ),
      reauthorize: vi.fn(),
    };

    TestBed.configureTestingModule({
      imports: [ApprovalCardComponent],
      providers: [
        provideRouter([]),
        { provide: AuthService, useValue: mockAuth },
        { provide: ApprovalsService, useValue: mockApprovals },
      ],
    });

    const fixture = TestBed.createComponent(ApprovalCardComponent);
    fixture.componentRef.setInput('detail', makeDetail({ separationOfDutiesEnforced: false }));
    fixture.detectChanges();

    const el = fixture.nativeElement as HTMLElement;
    const approveBtn = Array.from(el.querySelectorAll('button')).find((b) => b.textContent?.trim() === 'Approve')!;
    expect(approveBtn).toBeTruthy();
    approveBtn.click();
    fixture.detectChanges();

    expect(el.textContent).toContain('Updated by another approver');
    expect(el.textContent).toContain('ReconfirmationRequired');
  });

  it('refetches displayed approval and updates liveStatus when ResyncRequired SSE event arrives', () => {
    let realtimeListener = null as ((evt: ApprovalStatusChangedEvent) => void) | null;
    const mockRealtime = {
      subscribe: vi.fn((cb: (evt: ApprovalStatusChangedEvent) => void) => {
        realtimeListener = cb;
        return () => {
          realtimeListener = null;
        };
      }),
    };
    const mockAuth = {
      subject: () => 'approver-1',
      hasAnyRole: () => true,
      forceRefreshToken: vi.fn().mockResolvedValue('tok'),
    };
    const staleDetail = makeDetail({ status: 'DispatchPending', rowVersion: 2 });
    const refreshedDetail = makeDetail({ status: 'Executed', rowVersion: 3 });
    const mockApprovals = {
      getDetail: vi.fn().mockReturnValue(of(refreshedDetail)),
      decide: vi.fn(),
      reauthorize: vi.fn(),
    };

    TestBed.configureTestingModule({
      imports: [ApprovalCardComponent],
      providers: [
        provideRouter([]),
        { provide: AuthService, useValue: mockAuth },
        { provide: ApprovalsService, useValue: mockApprovals },
        { provide: ApprovalRealtimeService, useValue: mockRealtime },
      ],
    });

    const fixture = TestBed.createComponent(ApprovalCardComponent);
    fixture.componentRef.setInput('detail', staleDetail);
    fixture.detectChanges();

    const el = fixture.nativeElement as HTMLElement;
    const emitEvent = realtimeListener;
    expect(emitEvent).toBeTruthy();

    // First set liveStatus via an earlier matching SSE event so we verify liveStatus is updated (not masking refreshed detail)
    mockApprovals.getDetail.mockReturnValueOnce(of(staleDetail));
    emitEvent!({
      eventId: 'apr-1:2',
      approvalId: 'apr-1',
      workflowRunId: 'wf-1',
      toolName: 'create_change_request',
      targetResource: 'P-101',
      status: 'DispatchPending',
      requesterPrincipal: 'user:engineer-1',
      involvedDocumentIds: [],
      occurredAtUtc: new Date().toISOString(),
    });
    fixture.detectChanges();
    expect(el.textContent).toContain('DispatchPending');

    // Now ResyncRequired arrives with Guid.Empty -> refetches detail and updates liveStatus to Executed
    mockApprovals.getDetail.mockReturnValueOnce(of(refreshedDetail));
    emitEvent!({
      eventId: 'resync:12345',
      approvalId: '00000000-0000-0000-0000-000000000000',
      workflowRunId: '00000000-0000-0000-0000-000000000000',
      toolName: '',
      targetResource: '',
      status: 'ResyncRequired',
      requesterPrincipal: '',
      involvedDocumentIds: [],
      occurredAtUtc: new Date().toISOString(),
    });
    fixture.detectChanges();

    expect(mockApprovals.getDetail).toHaveBeenCalledWith('apr-1');
    expect(el.textContent).toContain('Executed');
  });

  it('ignores out-of-order stale detail responses across resync and matching-event refreshes', () => {
    let realtimeListener = null as ((evt: ApprovalStatusChangedEvent) => void) | null;
    const mockRealtime = {
      subscribe: vi.fn((cb: (evt: ApprovalStatusChangedEvent) => void) => {
        realtimeListener = cb;
        return () => {
          realtimeListener = null;
        };
      }),
    };
    const mockAuth = {
      subject: () => 'approver-1',
      hasAnyRole: () => true,
      forceRefreshToken: vi.fn().mockResolvedValue('tok'),
    };
    const firstResponse$ = new Subject<ApprovalDetailDto>();
    const secondResponse$ = new Subject<ApprovalDetailDto>();
    const mockApprovals = {
      getDetail: vi.fn()
        .mockReturnValueOnce(firstResponse$)
        .mockReturnValueOnce(secondResponse$),
      decide: vi.fn(),
      reauthorize: vi.fn(),
    };

    TestBed.configureTestingModule({
      imports: [ApprovalCardComponent],
      providers: [
        provideRouter([]),
        { provide: AuthService, useValue: mockAuth },
        { provide: ApprovalsService, useValue: mockApprovals },
        { provide: ApprovalRealtimeService, useValue: mockRealtime },
      ],
    });

    const fixture = TestBed.createComponent(ApprovalCardComponent);
    fixture.componentRef.setInput('detail', makeDetail({ status: 'Pending', rowVersion: 1 }));
    fixture.detectChanges();

    const emitEvent = realtimeListener;
    expect(emitEvent).toBeTruthy();

    // Start slow ResyncRequired request (seq 1)
    emitEvent!({
      eventId: 'resync:1',
      approvalId: '00000000-0000-0000-0000-000000000000',
      workflowRunId: '00000000-0000-0000-0000-000000000000',
      toolName: '',
      targetResource: '',
      status: 'ResyncRequired',
      requesterPrincipal: '',
      involvedDocumentIds: [],
      occurredAtUtc: new Date().toISOString(),
    });

    // Newer matching Executed event starts request (seq 2) and resolves FIRST
    emitEvent!({
      eventId: 'apr-1:3',
      approvalId: 'apr-1',
      workflowRunId: 'wf-1',
      toolName: 'create_change_request',
      targetResource: 'P-101',
      status: 'Executed',
      requesterPrincipal: 'user:engineer-1',
      involvedDocumentIds: [],
      occurredAtUtc: new Date().toISOString(),
    });
    secondResponse$.next(makeDetail({ status: 'Executed', rowVersion: 3 }));
    secondResponse$.complete();
    fixture.detectChanges();

    const el = fixture.nativeElement as HTMLElement;
    expect(el.textContent).toContain('Executed');

    // Older ResyncRequired response (v1 Pending) resolves LATE -> MUST be ignored!
    firstResponse$.next(makeDetail({ status: 'Pending', rowVersion: 1 }));
    firstResponse$.complete();
    fixture.detectChanges();

    expect(el.textContent).toContain('Executed');
    expect(el.querySelectorAll('button').length).toBe(0);
  });

  it('allows a strictly higher rowVersion response to supersede a newer failed refresh or older conflict outcome', () => {
    let realtimeListener = null as ((evt: ApprovalStatusChangedEvent) => void) | null;
    const mockRealtime = {
      subscribe: vi.fn((cb: (evt: ApprovalStatusChangedEvent) => void) => {
        realtimeListener = cb;
        return () => {
          realtimeListener = null;
        };
      }),
    };
    const mockAuth = {
      subject: () => 'approver-1',
      hasAnyRole: () => true,
      forceRefreshToken: vi.fn().mockResolvedValue('tok'),
    };
    const earlierInFlight$ = new Subject<ApprovalDetailDto>();
    const mockApprovals = {
      getDetail: vi.fn()
        .mockReturnValueOnce(earlierInFlight$)
        .mockReturnValueOnce(throwError(() => new Error('transient network error'))),
      decide: vi.fn(),
      reauthorize: vi.fn(),
    };

    TestBed.configureTestingModule({
      imports: [ApprovalCardComponent],
      providers: [
        provideRouter([]),
        { provide: AuthService, useValue: mockAuth },
        { provide: ApprovalsService, useValue: mockApprovals },
        { provide: ApprovalRealtimeService, useValue: mockRealtime },
      ],
    });

    const fixture = TestBed.createComponent(ApprovalCardComponent);
    fixture.componentRef.setInput('detail', makeDetail({ status: 'Pending', rowVersion: 1 }));
    fixture.detectChanges();

    const emitEvent = realtimeListener;
    expect(emitEvent).toBeTruthy();

    // Refresh #1 starts (seq 1)
    emitEvent!({
      eventId: 'resync:1',
      approvalId: '00000000-0000-0000-0000-000000000000',
      workflowRunId: '00000000-0000-0000-0000-000000000000',
      toolName: '',
      targetResource: '',
      status: 'ResyncRequired',
      requesterPrincipal: '',
      involvedDocumentIds: [],
      occurredAtUtc: new Date().toISOString(),
    });

    // Refresh #2 starts (seq 2) and fails, leaving detailLoadSeq = 2
    emitEvent!({
      eventId: 'resync:2',
      approvalId: '00000000-0000-0000-0000-000000000000',
      workflowRunId: '00000000-0000-0000-0000-000000000000',
      toolName: '',
      targetResource: '',
      status: 'ResyncRequired',
      requesterPrincipal: '',
      involvedDocumentIds: [],
      occurredAtUtc: new Date().toISOString(),
    });

    // Refresh #1 resolves with strictly higher rowVersion (3 > 1) -> MUST still be applied!
    earlierInFlight$.next(makeDetail({ status: 'Executed', rowVersion: 3 }));
    earlierInFlight$.complete();
    fixture.detectChanges();

    const el = fixture.nativeElement as HTMLElement;
    expect(el.textContent).toContain('Executed');
    expect(el.querySelectorAll('button').length).toBe(0);
  });

  it('resets live state when detail input switches to a different approval and ignores late responses for the old ID', () => {
    let realtimeListener = null as ((evt: ApprovalStatusChangedEvent) => void) | null;
    const mockRealtime = {
      subscribe: vi.fn((cb: (evt: ApprovalStatusChangedEvent) => void) => {
        realtimeListener = cb;
        return () => {
          realtimeListener = null;
        };
      }),
    };
    const mockAuth = {
      subject: () => 'approver-1',
      hasAnyRole: () => true,
      forceRefreshToken: vi.fn().mockResolvedValue('tok'),
    };
    const approvalA = makeDetail({ id: 'apr-A', targetResource: 'P-AAA', status: 'Pending', rowVersion: 1, payloadHash: 'a'.repeat(64) });
    const approvalB = makeDetail({ id: 'apr-B', targetResource: 'P-BBB', status: 'Pending', rowVersion: 1, payloadHash: 'b'.repeat(64) });
    const lateResponseForA$ = new Subject<ApprovalDetailDto>();
    const mockApprovals = {
      getDetail: vi.fn()
        .mockReturnValueOnce(of(makeDetail({ id: 'apr-A', targetResource: 'P-AAA', status: 'ReconfirmationRequired', rowVersion: 2, payloadHash: 'a'.repeat(64) })))
        .mockReturnValueOnce(lateResponseForA$),
      decide: vi.fn().mockReturnValue(of({ approval: makeDetail({ id: 'apr-B', targetResource: 'P-BBB', status: 'Executed', rowVersion: 2, payloadHash: 'b'.repeat(64) }), reconfirmationRequired: false, reauthorizationRequired: false })),
      reauthorize: vi.fn(),
    };

    TestBed.configureTestingModule({
      imports: [ApprovalCardComponent],
      providers: [
        provideRouter([]),
        { provide: AuthService, useValue: mockAuth },
        { provide: ApprovalsService, useValue: mockApprovals },
        { provide: ApprovalRealtimeService, useValue: mockRealtime },
      ],
    });

    const fixture = TestBed.createComponent(ApprovalCardComponent);
    fixture.componentRef.setInput('detail', approvalA);
    fixture.detectChanges();

    const emitEvent = realtimeListener;
    expect(emitEvent).toBeTruthy();

    // Resync populates liveDetail for approval A, then start another in-flight resync for A
    emitEvent!({
      eventId: 'resync:1',
      approvalId: '00000000-0000-0000-0000-000000000000',
      workflowRunId: '00000000-0000-0000-0000-000000000000',
      toolName: '',
      targetResource: '',
      status: 'ResyncRequired',
      requesterPrincipal: '',
      involvedDocumentIds: [],
      occurredAtUtc: new Date().toISOString(),
    });
    fixture.detectChanges();
    expect((fixture.nativeElement as HTMLElement).textContent).toContain('P-AAA');

    emitEvent!({
      eventId: 'resync:2',
      approvalId: '00000000-0000-0000-0000-000000000000',
      workflowRunId: '00000000-0000-0000-0000-000000000000',
      toolName: '',
      targetResource: '',
      status: 'ResyncRequired',
      requesterPrincipal: '',
      involvedDocumentIds: [],
      occurredAtUtc: new Date().toISOString(),
    });

    // Inbox switches selection to approval B -> live state for A must reset immediately
    fixture.componentRef.setInput('detail', approvalB);
    fixture.detectChanges();

    // Late response for A arrives with higher rowVersion -> MUST be ignored!
    lateResponseForA$.next(makeDetail({ id: 'apr-A', targetResource: 'P-AAA', status: 'Executed', rowVersion: 9 }));
    lateResponseForA$.complete();
    fixture.detectChanges();

    const el = fixture.nativeElement as HTMLElement;
    expect(el.textContent).toContain('P-BBB');
    expect(el.textContent).not.toContain('P-AAA');

    // Submitting Approve submits for approval B, not approval A
    const approveBtn = Array.from(el.querySelectorAll('button')).find((b) => b.textContent?.trim() === 'Approve')!;
    expect(approveBtn).toBeTruthy();
    approveBtn.click();
    fixture.detectChanges();

    expect(mockApprovals.decide).toHaveBeenCalledWith('apr-B', 'Approve', 1, 'b'.repeat(64), null, null);
  });

  it('rejects stale v2 refresh after newer Executed v3 SSE event even when the v3 refresh fails', () => {
    let realtimeListener = null as ((evt: ApprovalStatusChangedEvent) => void) | null;
    const mockRealtime = {
      subscribe: vi.fn((cb: (evt: ApprovalStatusChangedEvent) => void) => {
        realtimeListener = cb;
        return () => {
          realtimeListener = null;
        };
      }),
    };
    const mockAuth = {
      subject: () => 'approver-1',
      hasAnyRole: () => true,
      forceRefreshToken: vi.fn().mockResolvedValue('tok'),
    };
    const refresh1$ = new Subject<ApprovalDetailDto>();
    const mockApprovals = {
      getDetail: vi.fn()
        .mockReturnValueOnce(refresh1$)
        .mockReturnValueOnce(throwError(() => new Error('transient error on v3 fetch'))),
      decide: vi.fn(),
      reauthorize: vi.fn(),
    };

    TestBed.configureTestingModule({
      imports: [ApprovalCardComponent],
      providers: [
        provideRouter([]),
        { provide: AuthService, useValue: mockAuth },
        { provide: ApprovalsService, useValue: mockApprovals },
        { provide: ApprovalRealtimeService, useValue: mockRealtime },
      ],
    });

    const fixture = TestBed.createComponent(ApprovalCardComponent);
    fixture.componentRef.setInput('detail', makeDetail({ status: 'Pending', rowVersion: 1 }));
    fixture.detectChanges();

    const emitEvent = realtimeListener;
    expect(emitEvent).toBeTruthy();

    // Refresh #1 starts (while displayed detail is v1)
    emitEvent!({
      eventId: 'resync:1',
      approvalId: '00000000-0000-0000-0000-000000000000',
      workflowRunId: '00000000-0000-0000-0000-000000000000',
      toolName: '',
      targetResource: '',
      status: 'ResyncRequired',
      requesterPrincipal: '',
      involvedDocumentIds: [],
      occurredAtUtc: new Date().toISOString(),
    });

    // Executed v3 SSE arrives (and its refresh #2 fails)
    emitEvent!({
      eventId: 'apr-1:3',
      approvalId: 'apr-1',
      workflowRunId: 'wf-1',
      toolName: 'create_change_request',
      targetResource: 'P-101',
      status: 'Executed',
      requesterPrincipal: 'user:engineer-1',
      involvedDocumentIds: [],
      occurredAtUtc: new Date().toISOString(),
    });
    fixture.detectChanges();

    // Refresh #1 resolves with stale v2 AwaitingReauthorization -> MUST be rejected (2 < 3)!
    refresh1$.next(makeDetail({ status: 'AwaitingReauthorization', rowVersion: 2 }));
    refresh1$.complete();
    fixture.detectChanges();

    const el = fixture.nativeElement as HTMLElement;
    expect(el.textContent).toContain('Executed');
    expect(el.querySelectorAll('button').length).toBe(0);
  });

  it('accepts earlier GET returning v3 matching SSE floor when displayed detail is v1 and later refresh fails', () => {
    let realtimeListener = null as ((evt: ApprovalStatusChangedEvent) => void) | null;
    const mockRealtime = {
      subscribe: vi.fn((cb: (evt: ApprovalStatusChangedEvent) => void) => {
        realtimeListener = cb;
        return () => {
          realtimeListener = null;
        };
      }),
    };
    const mockAuth = {
      subject: () => 'approver-1',
      hasAnyRole: () => true,
      forceRefreshToken: vi.fn().mockResolvedValue('tok'),
    };
    const refresh1$ = new Subject<ApprovalDetailDto>();
    const v3Hash = 'c'.repeat(64);
    const v3Detail = makeDetail({
      status: 'ReconfirmationRequired',
      rowVersion: 3,
      payloadHash: v3Hash,
      afterStateJson: '{"title":"Fresh v3 diff"}',
    });
    const mockApprovals = {
      getDetail: vi.fn()
        .mockReturnValueOnce(refresh1$)
        .mockReturnValueOnce(throwError(() => new Error('later refresh failed'))),
      decide: vi.fn().mockReturnValue(of({ approval: makeDetail({ status: 'Executed', rowVersion: 4, payloadHash: v3Hash }), reconfirmationRequired: false, reauthorizationRequired: false })),
      reauthorize: vi.fn(),
    };

    TestBed.configureTestingModule({
      imports: [ApprovalCardComponent],
      providers: [
        provideRouter([]),
        { provide: AuthService, useValue: mockAuth },
        { provide: ApprovalsService, useValue: mockApprovals },
        { provide: ApprovalRealtimeService, useValue: mockRealtime },
      ],
    });

    const fixture = TestBed.createComponent(ApprovalCardComponent);
    fixture.componentRef.setInput('detail', makeDetail({ status: 'Pending', rowVersion: 1 }));
    fixture.detectChanges();

    const emitEvent = realtimeListener;
    expect(emitEvent).toBeTruthy();

    // Refresh #1 starts (seq 1) while displayed detail is v1
    emitEvent!({
      eventId: 'resync:1',
      approvalId: '00000000-0000-0000-0000-000000000000',
      workflowRunId: '00000000-0000-0000-0000-000000000000',
      toolName: '',
      targetResource: '',
      status: 'ResyncRequired',
      requesterPrincipal: '',
      involvedDocumentIds: [],
      occurredAtUtc: new Date().toISOString(),
    });

    // Matching SSE v3 raises highestObservedSseVersion to 3, and its refresh #2 (seq 2) fails
    emitEvent!({
      eventId: 'apr-1:3',
      approvalId: 'apr-1',
      workflowRunId: 'wf-1',
      toolName: 'create_change_request',
      targetResource: 'P-101',
      status: 'ReconfirmationRequired',
      requesterPrincipal: 'user:engineer-1',
      involvedDocumentIds: [],
      occurredAtUtc: new Date().toISOString(),
    });

    // Refresh #1 resolves with v3 (> displayed v1, == SSE floor v3) -> MUST be accepted so card has fresh rowVersion & payloadHash!
    refresh1$.next(v3Detail);
    refresh1$.complete();
    fixture.detectChanges();

    const el = fixture.nativeElement as HTMLElement;
    expect(el.textContent).toContain('Fresh v3 diff');

    const confirmBtn = Array.from(el.querySelectorAll('button')).find((b) => b.textContent?.includes('Confirm'))!;
    expect(confirmBtn).toBeTruthy();
    confirmBtn.click();
    fixture.detectChanges();

    expect(mockApprovals.decide).toHaveBeenCalledWith('apr-1', 'Confirm', 3, v3Hash, null, null);
  });
});
