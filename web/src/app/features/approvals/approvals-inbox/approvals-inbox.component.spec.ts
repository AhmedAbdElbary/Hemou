import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { of } from 'rxjs';
import { describe, expect, it, vi } from 'vitest';
import { ApprovalsService } from '../../../core/approvals/approvals.service';
import { AuthService } from '../../../core/auth/auth.service';
import { ApprovalsInboxComponent } from './approvals-inbox.component';

describe('ApprovalsInboxComponent', () => {
  it('separates Pending and History tabs', () => {
    const mockApprovals = {
      list: vi.fn().mockReturnValue(
        of([
          {
            id: 'apr-pending',
            workflowRunId: 'wf-1',
            toolName: 'create_change_request',
            targetResource: 'P-101',
            status: 'Pending',
            requesterPrincipal: 'user:eng-1',
            expiresAtUtc: new Date(Date.now() + 3600_000).toISOString(),
            createdAtUtc: new Date().toISOString(),
            rowVersion: 1,
            separationOfDutiesEnforced: true,
          },
          {
            id: 'apr-done',
            workflowRunId: 'wf-2',
            toolName: 'update_work_order',
            targetResource: 'WO-1001',
            status: 'Executed',
            requesterPrincipal: 'user:eng-1',
            expiresAtUtc: new Date(Date.now() + 3600_000).toISOString(),
            createdAtUtc: new Date().toISOString(),
            rowVersion: 2,
            separationOfDutiesEnforced: true,
          },
        ]),
      ),
      getDetail: vi.fn().mockReturnValue(
        of({
          id: 'apr-pending',
          workflowRunId: 'wf-1',
          toolName: 'create_change_request',
          targetResource: 'P-101',
          beforeStateJson: '{}',
          afterStateJson: '{}',
          finalValidatedArgsJson: '{}',
          involvedDocumentIds: [],
          status: 'Pending',
          requesterPrincipal: 'user:eng-1',
          idempotencyKey: 'k-1',
          payloadHash: 'a'.repeat(64),
          expiresAtUtc: new Date(Date.now() + 3600_000).toISOString(),
          createdAtUtc: new Date().toISOString(),
          rowVersion: 1,
          separationOfDutiesEnforced: true,
        }),
      ),
    };

    const mockAuth = {
      subject: () => 'approver-1',
      hasAnyRole: () => true,
    };

    TestBed.configureTestingModule({
      imports: [ApprovalsInboxComponent],
      providers: [
        provideRouter([]),
        { provide: ApprovalsService, useValue: mockApprovals },
        { provide: AuthService, useValue: mockAuth },
      ],
    });

    const fixture = TestBed.createComponent(ApprovalsInboxComponent);
    fixture.detectChanges();

    const el = fixture.nativeElement as HTMLElement;
    expect(el.textContent).toContain('Pending (1)');
    expect(el.textContent).toContain('History (1)');
    expect(el.querySelectorAll('.approval-list li').length).toBe(1);
    expect(el.querySelector('.approval-list')?.textContent).toContain('create_change_request');
  });
});
