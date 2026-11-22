import { Component, OnDestroy, OnInit, computed, inject, signal } from '@angular/core';
import { ApprovalDetailDto, ApprovalSummaryDto } from '../../../core/approvals/approval.models';
import { ApprovalRealtimeService } from '../../../core/approvals/approval-realtime.service';
import { ApprovalsService } from '../../../core/approvals/approvals.service';
import { I18nService } from '../../../core/i18n/i18n.service';
import { ApprovalCardComponent } from '../approval-card/approval-card.component';

@Component({
  selector: 'app-approvals-inbox',
  standalone: true,
  imports: [ApprovalCardComponent],
  template: `
    <div class="inbox-page">
      <header class="inbox-header">
        <h1>{{ i18n.t('approvals.inboxTitle') }}</h1>
        <div class="tabs" role="tablist">
          <button
            type="button"
            role="tab"
            [attr.aria-selected]="activeTab() === 'pending'"
            [class.active]="activeTab() === 'pending'"
            (click)="activeTab.set('pending')"
          >
            {{ i18n.t('approvals.pendingTab') }} ({{ pendingItems().length }})
          </button>
          <button
            type="button"
            role="tab"
            [attr.aria-selected]="activeTab() === 'history'"
            [class.active]="activeTab() === 'history'"
            (click)="activeTab.set('history')"
          >
            {{ i18n.t('approvals.historyTab') }} ({{ historyItems().length }})
          </button>
        </div>
      </header>

      @if (loading()) {
        <p>{{ i18n.t('approvals.loading') }}</p>
      } @else if (visibleItems().length === 0) {
        <p class="empty">{{ i18n.t('approvals.empty') }}</p>
      } @else {
        <div class="inbox-layout">
          <ul class="approval-list">
            @for (item of visibleItems(); track item.id) {
              <li
                [class.selected]="selectedId() === item.id"
                (click)="selectItem(item.id)"
              >
                <div class="row-top">
                  <strong>{{ item.toolName }}</strong>
                  <span class="status">{{ item.status }}</span>
                </div>
                <div class="row-sub">{{ item.targetResource }} · {{ item.requesterPrincipal }}</div>
              </li>
            }
          </ul>
          <div class="detail-pane">
            @if (selectedDetail()) {
              <app-approval-card [detail]="selectedDetail()" (decided)="refresh()" />
            }
          </div>
        </div>
      }
    </div>
  `,
  styles: `
    .inbox-page { padding: 16px; max-width: 1100px; margin: 0 auto; }
    .inbox-header { display: flex; justify-content: space-between; align-items: center; margin-bottom: 16px; }
    .tabs { display: flex; gap: 8px; }
    .tabs button { padding: 6px 12px; border: 1px solid #d0d7de; border-radius: 6px; background: #fff; cursor: pointer; }
    .tabs button.active { background: #0969da; color: #fff; border-color: #0969da; }
    .inbox-layout { display: grid; grid-template-columns: 320px 1fr; gap: 16px; }
    .approval-list { list-style: none; padding: 0; margin: 0; border: 1px solid #d0d7de; border-radius: 8px; }
    .approval-list li { padding: 10px 12px; border-bottom: 1px solid #eaeef2; cursor: pointer; }
    .approval-list li.selected { background: #ddf4ff; }
    .row-top { display: flex; justify-content: space-between; }
    .row-sub { font-size: 0.82rem; color: #57606a; margin-top: 4px; }
  `,
})
export class ApprovalsInboxComponent implements OnInit, OnDestroy {
  private readonly approvalsService = inject(ApprovalsService);
  private readonly realtime = inject(ApprovalRealtimeService, { optional: true });
  protected readonly i18n = inject(I18nService);

  protected readonly items = signal<ApprovalSummaryDto[]>([]);
  protected readonly loading = signal(true);
  protected readonly activeTab = signal<'pending' | 'history'>('pending');
  protected readonly selectedId = signal<string | null>(null);
  protected readonly selectedDetail = signal<ApprovalDetailDto | null>(null);

  protected readonly pendingItems = computed(() =>
    this.items().filter((i) =>
      i.status === 'Pending' ||
      i.status === 'ReconfirmationRequired' ||
      i.status === 'DispatchPending' ||
      i.status === 'AwaitingReauthorization',
    ),
  );

  protected readonly historyItems = computed(() =>
    this.items().filter((i) =>
      i.status === 'Executed' ||
      i.status === 'Rejected' ||
      i.status === 'Expired' ||
      i.status === 'Failed',
    ),
  );

  protected readonly visibleItems = computed(() =>
    this.activeTab() === 'pending' ? this.pendingItems() : this.historyItems(),
  );

  private unsubscribeRealtime: (() => void) | null = null;

  ngOnInit(): void {
    this.refresh();
    if (this.realtime) {
      this.unsubscribeRealtime = this.realtime.subscribe(() => {
        this.refresh();
      });
    }
  }

  ngOnDestroy(): void {
    this.unsubscribeRealtime?.();
  }

  protected refresh(): void {
    this.approvalsService.list().subscribe({
      next: (list) => {
        this.items.set(list);
        this.loading.set(false);
        const currentSelected = this.selectedId();
        if (currentSelected) {
          this.selectItem(currentSelected);
        } else if (this.visibleItems().length > 0) {
          this.selectItem(this.visibleItems()[0].id);
        }
      },
      error: () => {
        this.loading.set(false);
      },
    });
  }

  protected selectItem(id: string): void {
    this.selectedId.set(id);
    this.approvalsService.getDetail(id).subscribe({
      next: (d) => this.selectedDetail.set(d),
      error: () => undefined,
    });
  }
}
