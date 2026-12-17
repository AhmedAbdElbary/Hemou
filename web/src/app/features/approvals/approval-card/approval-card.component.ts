import { Component, OnDestroy, OnInit, computed, effect, inject, input, output, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { ApprovalDetailDto, DecideApprovalOutcomeDto } from '../../../core/approvals/approval.models';
import { ApprovalRealtimeService } from '../../../core/approvals/approval-realtime.service';
import { ApprovalsService } from '../../../core/approvals/approvals.service';
import { AuthService } from '../../../core/auth/auth.service';
import { ApprovalRequiredEventDto } from '../../../core/chat/chat-stream-event';
import { I18nService } from '../../../core/i18n/i18n.service';

@Component({
  selector: 'app-approval-card',
  standalone: true,
  imports: [FormsModule, RouterLink],
  template: `
    <section class="approval-card" [attr.data-approval-id]="approvalId()">
      <header class="approval-header">
        <div>
          <strong>{{ toolName() }}</strong>
          <span class="target-badge">{{ targetResource() }}</span>
          @if (targetVersionETag()) {
            <span class="etag-badge">{{ i18n.t('approvals.version') }} {{ targetVersionETag() }}</span>
          }
        </div>
        <span class="status-pill" [attr.data-status]="status()">{{ status() }}</span>
      </header>

      @if (requesterPrincipal()) {
        <div class="meta-row">
          <span>{{ i18n.t('approvals.requester') }}: {{ requesterPrincipal() }}</span>
          <span>{{ i18n.t('approvals.expires') }}: {{ expiryCountdown() }}</span>
          @if (workflowRunId()) {
            <a [routerLink]="['/workflows', workflowRunId()]">{{ i18n.t('approvals.viewWorkflow') }}</a>
          }
        </div>
      }

      <div class="diff-grid">
        <div class="diff-pane">
          <div class="diff-label">{{ i18n.t('approvals.beforeState') }}</div>
          <pre>{{ formatJson(beforeStateJson()) }}</pre>
        </div>
        <div class="diff-pane">
          <div class="diff-label">{{ i18n.t('approvals.afterState') }}</div>
          <pre>{{ formatJson(afterStateJson()) }}</pre>
        </div>
      </div>

      @if (executionResponseJson()) {
        <div class="execution-result" role="status">
          <strong>{{ i18n.t('approvals.executedResult') }}:</strong>
          <pre>{{ formatJson(executionResponseJson()!) }}</pre>
        </div>
      }

      @if (status() === 'ReconfirmationRequired') {
        <div class="notice-banner" role="alert">
          {{ i18n.t('approvals.reconfirmationNotice') }}
        </div>
      }

      @if (status() === 'AwaitingReauthorization') {
        <div class="notice-banner" role="alert">
          {{ i18n.t('approvals.reauthorizationNotice') }}
        </div>
      }

      @if (errorMessage()) {
        <div class="error-banner" role="alert">{{ errorMessage() }}</div>
      }

      @if (canDecide()) {
        @if (editing()) {
          <div class="edit-box">
            <label>
              {{ i18n.t('approvals.editedArgsLabel') }}
              <textarea rows="4" [(ngModel)]="editedArgsDraft"></textarea>
            </label>
            <label>
              {{ i18n.t('approvals.decisionNoteLabel') }}
              <input type="text" [(ngModel)]="decisionNoteDraft" />
            </label>
            <div class="actions">
              <button type="button" [disabled]="busy()" (click)="submitEditAndApprove()">
                {{ i18n.t('approvals.submitEdit') }}
              </button>
              <button type="button" class="secondary" [disabled]="busy()" (click)="editing.set(false)">
                {{ i18n.t('chat.cancel') }}
              </button>
            </div>
          </div>
        } @else {
          <div class="note-row">
            <input
              type="text"
              [placeholder]="i18n.t('approvals.decisionNotePlaceholder')"
              [(ngModel)]="decisionNoteDraft"
            />
          </div>
          <div class="actions">
            @if (status() === 'Pending') {
              <button type="button" [disabled]="busy()" (click)="approve()">
                {{ i18n.t('approvals.approve') }}
              </button>
              <button type="button" class="secondary" [disabled]="busy()" (click)="startEdit()">
                {{ i18n.t('approvals.editAndApprove') }}
              </button>
              <button type="button" class="danger" [disabled]="busy()" (click)="reject()">
                {{ i18n.t('approvals.reject') }}
              </button>
            } @else if (status() === 'ReconfirmationRequired') {
              <button type="button" [disabled]="busy()" (click)="confirm()">
                {{ i18n.t('approvals.confirm') }}
              </button>
              <button type="button" class="danger" [disabled]="busy()" (click)="reject()">
                {{ i18n.t('approvals.reject') }}
              </button>
            } @else if (status() === 'AwaitingReauthorization') {
              <button type="button" [disabled]="busy()" (click)="reauthorizeAndRetry()">
                {{ i18n.t('approvals.reauthorizeAndRetry') }}
              </button>
            }
          </div>
        }
      } @else if (separationOfDutiesEnforced() && isRequesterSelf()) {
        <div class="sod-hint">{{ i18n.t('approvals.sodRequesterHint') }}</div>
      }
    </section>
  `,
  styles: `
    .approval-card {
      border: 1px solid #d0d7de;
      border-radius: 8px;
      padding: 12px;
      margin: 8px 0;
      background: #f6f8fa;
    }
    .approval-header {
      display: flex;
      justify-content: space-between;
      align-items: center;
      gap: 8px;
      margin-bottom: 6px;
    }
    .target-badge, .etag-badge, .status-pill {
      display: inline-block;
      padding: 2px 8px;
      border-radius: 12px;
      font-size: 0.78rem;
      margin-left: 6px;
      background: #eaeef2;
    }
    .status-pill[data-status='Executed'] { background: #dafbe1; color: #116329; }
    .status-pill[data-status='Rejected'],
    .status-pill[data-status='Expired'],
    .status-pill[data-status='Failed'] { background: #ffebe9; color: #82071e; }
    .status-pill[data-status='ReconfirmationRequired'],
    .status-pill[data-status='AwaitingReauthorization'] { background: #fff8c5; color: #6f4e00; }
    .meta-row {
      display: flex;
      flex-wrap: wrap;
      gap: 12px;
      font-size: 0.82rem;
      color: #57606a;
      margin-bottom: 8px;
    }
    .diff-grid {
      display: grid;
      grid-template-columns: 1fr 1fr;
      gap: 8px;
      margin-bottom: 8px;
    }
    .diff-pane pre, .execution-result pre {
      background: #ffffff;
      border: 1px solid #d0d7de;
      border-radius: 6px;
      padding: 8px;
      font-size: 0.78rem;
      overflow-x: auto;
      margin: 4px 0 0;
    }
    .diff-label { font-size: 0.75rem; font-weight: 600; color: #57606a; }
    .notice-banner {
      background: #fff8c5;
      border: 1px solid #d4a72c;
      padding: 8px;
      border-radius: 6px;
      margin-bottom: 8px;
      font-size: 0.85rem;
    }
    .error-banner {
      background: #ffebe9;
      border: 1px solid #cf222e;
      color: #82071e;
      padding: 8px;
      border-radius: 6px;
      margin-bottom: 8px;
      font-size: 0.85rem;
    }
    .actions { display: flex; gap: 8px; flex-wrap: wrap; margin-top: 8px; }
    .actions button {
      padding: 6px 12px;
      border-radius: 6px;
      border: 1px solid #1f883d;
      background: #1f883d;
      color: #fff;
      cursor: pointer;
    }
    .actions button.secondary { background: #ffffff; color: #24292f; border-color: #d0d7de; }
    .actions button.danger { background: #cf222e; border-color: #cf222e; }
    .actions button:disabled { opacity: 0.6; cursor: not-allowed; }
    .edit-box textarea, .edit-box input, .note-row input {
      width: 100%;
      box-sizing: border-box;
      padding: 6px;
      border: 1px solid #d0d7de;
      border-radius: 6px;
      margin-top: 4px;
    }
    .sod-hint { font-size: 0.8rem; color: #57606a; font-style: italic; }
  `,
})
export class ApprovalCardComponent implements OnInit, OnDestroy {
  private readonly approvalsService = inject(ApprovalsService);
  private readonly realtime = inject(ApprovalRealtimeService, { optional: true });
  private readonly auth = inject(AuthService);
  protected readonly i18n = inject(I18nService);

  readonly initialEvent = input<ApprovalRequiredEventDto | null>(null);
  readonly detail = input<ApprovalDetailDto | null>(null);
  readonly decided = output<DecideApprovalOutcomeDto>();

  protected readonly liveDetail = signal<ApprovalDetailDto | null>(null);
  protected readonly liveStatus = signal<string | null>(null);
  protected readonly executionResponseJson = signal<string | null>(null);
  protected readonly busy = signal(false);
  protected readonly editing = signal(false);
  protected readonly errorMessage = signal<string | null>(null);
  protected readonly nowMs = signal(Date.now());

  protected editedArgsDraft = '';
  protected decisionNoteDraft = '';

  private unsubscribeRealtime: (() => void) | null = null;
  private timer: ReturnType<typeof setInterval> | null = null;
  private detailLoadSeq = 0;
  private lastInputApprovalId: string | null = null;
  private highestObservedSseVersion = 0;

  private readonly inputApprovalId = computed(() => this.detail()?.id ?? this.initialEvent()?.approvalId ?? '');
  protected readonly approvalId = computed(() => this.inputApprovalId() || this.liveDetail()?.id || '');
  protected readonly workflowRunId = computed(() => this.liveDetail()?.workflowRunId ?? this.detail()?.workflowRunId ?? this.initialEvent()?.workflowRunId ?? '');
  protected readonly toolName = computed(() => this.liveDetail()?.toolName ?? this.detail()?.toolName ?? this.initialEvent()?.toolName ?? '');
  protected readonly targetResource = computed(() => this.liveDetail()?.targetResource ?? this.detail()?.targetResource ?? this.initialEvent()?.targetResource ?? '');
  protected readonly targetVersionETag = computed(() => this.liveDetail()?.targetVersionETag ?? this.detail()?.targetVersionETag ?? this.initialEvent()?.targetVersionETag ?? null);
  protected readonly beforeStateJson = computed(() => this.liveDetail()?.beforeStateJson ?? this.detail()?.beforeStateJson ?? this.initialEvent()?.beforeStateJson ?? '{}');
  protected readonly afterStateJson = computed(() => this.liveDetail()?.afterStateJson ?? this.detail()?.afterStateJson ?? this.initialEvent()?.afterStateJson ?? '{}');
  protected readonly requesterPrincipal = computed(() => this.liveDetail()?.requesterPrincipal ?? this.detail()?.requesterPrincipal ?? null);
  protected readonly expiresAtUtc = computed(() => this.liveDetail()?.expiresAtUtc ?? this.detail()?.expiresAtUtc ?? this.initialEvent()?.expiresAtUtc ?? '');
  protected readonly status = computed(() => this.liveStatus() ?? this.liveDetail()?.status ?? this.detail()?.status ?? this.initialEvent()?.status ?? 'Pending');

  protected readonly separationOfDutiesEnforced = computed(() =>
    this.liveDetail()?.separationOfDutiesEnforced ?? this.detail()?.separationOfDutiesEnforced ?? true,
  );

  protected readonly isRequesterSelf = computed(() => {
    const sub = this.auth.subject();
    const req = this.requesterPrincipal();
    return Boolean(sub && req && req.toLowerCase() === `user:${sub.toLowerCase()}`);
  });

  protected readonly canDecide = computed(() => {
    const isApprover = this.auth.hasAnyRole(['Approver', 'Admin']);
    const st = this.status();
    const actionable = st === 'Pending' || st === 'ReconfirmationRequired' || st === 'AwaitingReauthorization';
    const sodBlocked = this.separationOfDutiesEnforced() && this.isRequesterSelf();
    return isApprover && actionable && !sodBlocked;
  });

  protected readonly expiryCountdown = computed(() => {
    const exp = this.expiresAtUtc();
    if (!exp) {
      return '';
    }
    const diffSec = Math.max(0, Math.floor((Date.parse(exp) - this.nowMs()) / 1000));
    const mins = Math.floor(diffSec / 60);
    const secs = diffSec % 60;
    return `${mins}m ${secs}s`;
  });

  constructor() {
    effect(() => {
      const nextId = this.inputApprovalId();
      if (this.lastInputApprovalId !== null && nextId !== this.lastInputApprovalId) {
        this.detailLoadSeq++;
        this.highestObservedSseVersion = 0;
        this.liveDetail.set(null);
        this.liveStatus.set(null);
        this.editing.set(false);
        this.errorMessage.set(null);
        this.executionResponseJson.set(null);
      }
      this.lastInputApprovalId = nextId;
    });
  }

  ngOnInit(): void {
    this.timer = setInterval(() => this.nowMs.set(Date.now()), 1000);
    const id = this.approvalId();
    if (id && !this.detail()) {
      this.refreshDetail(id);
    }

    if (this.realtime) {
      this.unsubscribeRealtime = this.realtime.subscribe((evt) => {
        const currentId = this.approvalId();
        if (!currentId) {
          return;
        }
        if (evt.status === 'ResyncRequired') {
          this.refreshDetail(currentId);
          return;
        }
        if (evt.approvalId === currentId) {
          const sseVersion = this.parseEventRowVersion(evt.eventId);
          if (sseVersion !== null) {
            if (sseVersion < this.highestObservedSseVersion) {
              return;
            }
            this.highestObservedSseVersion = Math.max(this.highestObservedSseVersion, sseVersion);
          }
          this.liveStatus.set(evt.status);
          this.refreshDetail(evt.approvalId);
        }
      });
    }
  }

  ngOnDestroy(): void {
    if (this.timer) {
      clearInterval(this.timer);
    }
    this.unsubscribeRealtime?.();
  }

  protected startEdit(): void {
    this.editedArgsDraft = this.liveDetail()?.finalValidatedArgsJson ?? this.detail()?.finalValidatedArgsJson ?? '{}';
    this.editing.set(true);
  }

  protected approve(): void {
    this.runDecision('Approve');
  }

  protected submitEditAndApprove(): void {
    this.runDecision('EditAndApprove', this.editedArgsDraft);
  }

  protected confirm(): void {
    this.runDecision('Confirm');
  }

  protected reject(): void {
    this.runDecision('Reject');
  }

  protected async reauthorizeAndRetry(): Promise<void> {
    const id = this.approvalId();
    const current = this.liveDetail() ?? this.detail();
    if (!id || !current) {
      return;
    }
    this.busy.set(true);
    this.errorMessage.set(null);
    try {
      await this.auth.forceRefreshToken();
      this.approvalsService.reauthorize(id, current.rowVersion, current.payloadHash).subscribe({
        next: (outcome) => this.applyOutcome(outcome),
        error: (err) => this.handleError(err),
      });
    } catch {
      this.busy.set(false);
      this.errorMessage.set(this.i18n.t('approvals.reauthorizeFailed'));
    }
  }

  private runDecision(action: 'Approve' | 'EditAndApprove' | 'Confirm' | 'Reject', editedArgs?: string): void {
    const id = this.approvalId();
    const current = this.liveDetail() ?? this.detail();
    if (!id || !current) {
      return;
    }
    this.busy.set(true);
    this.errorMessage.set(null);
    this.approvalsService
      .decide(id, action, current.rowVersion, current.payloadHash, editedArgs ?? null, this.decisionNoteDraft || null)
      .subscribe({
        next: (outcome) => this.applyOutcome(outcome),
        error: (err) => this.handleError(err),
      });
  }

  private refreshDetail(id: string): void {
    const seq = ++this.detailLoadSeq;
    this.approvalsService.getDetail(id).subscribe({
      next: (d) => this.applyRefreshedDetail(d, id, seq),
      error: () => undefined,
    });
  }

  private applyRefreshedDetail(refreshed: ApprovalDetailDto, expectedId: string, seq: number): void {
    if (refreshed.id !== expectedId || refreshed.id !== this.approvalId()) {
      return;
    }
    const current = this.liveDetail() ?? this.detail();
    const currentVersion = current?.rowVersion ?? 0;
    const minVersion = Math.max(currentVersion, this.highestObservedSseVersion);
    if (refreshed.rowVersion < minVersion) {
      return;
    }
    if (currentVersion > 0 && refreshed.rowVersion === currentVersion && seq !== this.detailLoadSeq) {
      return;
    }
    if (currentVersion === 0 && minVersion === 0 && seq !== this.detailLoadSeq) {
      return;
    }
    this.highestObservedSseVersion = Math.max(this.highestObservedSseVersion, refreshed.rowVersion);
    this.liveDetail.set(refreshed);
    this.liveStatus.set(refreshed.status);
  }

  private parseEventRowVersion(eventId: string | undefined): number | null {
    if (!eventId) {
      return null;
    }
    const parts = eventId.split(':');
    if (parts.length < 2) {
      return null;
    }
    const parsed = Number(parts[1]);
    return Number.isInteger(parsed) && parsed > 0 ? parsed : null;
  }

  private applyOutcome(outcome: DecideApprovalOutcomeDto): void {
    this.busy.set(false);
    if (outcome.approval.id !== this.approvalId()) {
      return;
    }
    this.detailLoadSeq++;
    this.editing.set(false);
    this.highestObservedSseVersion = Math.max(this.highestObservedSseVersion, outcome.approval.rowVersion);
    this.liveDetail.set(outcome.approval);
    this.liveStatus.set(outcome.approval.status);
    if (outcome.executionResponseJson) {
      this.executionResponseJson.set(outcome.executionResponseJson);
    }
    this.decided.emit(outcome);
  }

  private handleError(err: unknown): void {
    this.busy.set(false);
    const problem = (err as { status?: number; error?: { detail?: string; title?: string; approval?: ApprovalDetailDto } })?.error;
    if (problem?.approval && problem.approval.id === this.approvalId()) {
      this.detailLoadSeq++;
      this.highestObservedSseVersion = Math.max(this.highestObservedSseVersion, problem.approval.rowVersion);
      this.liveDetail.set(problem.approval);
      this.liveStatus.set(problem.approval.status);
      this.editing.set(false);
    }
    this.errorMessage.set(problem?.detail || problem?.title || this.i18n.t('approvals.actionFailed'));
  }

  protected formatJson(raw: string): string {
    try {
      return JSON.stringify(JSON.parse(raw), null, 2);
    } catch {
      return raw;
    }
  }
}
