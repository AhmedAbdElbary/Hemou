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
    <div class="workspace">
      <header class="page-heading">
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
          <ul class="surface approval-list">
            @for (item of visibleItems(); track item.id) {
              <li
                [class.selected]="selectedId() === item.id"
                (click)="selectItem(item.id)"
              >
                <button type="button" [attr.aria-current]="selectedId() === item.id ? 'true' : null">
                  <span class="row-top">
                    <strong>{{ item.toolName }}</strong>
                    <span class="badge">{{ item.status }}</span>
                  </span>
                  <span class="row-sub">{{ item.targetResource }} · {{ item.requesterPrincipal }}</span>
                </button>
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
    .page-heading h1 { margin: 0; }
    .tabs { display: flex; flex-wrap: wrap; gap: 4px; border-bottom: 2px solid var(--line); }
    .tabs button { padding: 10px 14px; border: 0; border-bottom: 3px solid transparent; background: none; color: var(--muted); font: inherit; font-weight: 600; cursor: pointer; }
    .tabs button.active { border-bottom-color: var(--accent); color: var(--ink); }
    .inbox-layout { display: grid; grid-template-columns: minmax(0, 320px) minmax(0, 1fr); gap: var(--section-gap); align-items: start; }
    .approval-list { list-style: none; padding: 0; margin: 0; overflow: hidden; }
    .approval-list li { border-bottom: 1px solid var(--line); cursor: pointer; }
    .approval-list button { display: block; width: 100%; padding: 12px 14px; border: 0; background: none; color: var(--ink); font: inherit; text-align: left; cursor: pointer; overflow-wrap: anywhere; }
    .approval-list button:focus-visible { outline-offset: -3px; }
    .approval-list li.selected { background: var(--tint); box-shadow: inset 4px 0 0 var(--accent); }
    .row-top { display: flex; flex-wrap: wrap; justify-content: space-between; gap: 8px; margin-bottom: 8px; }
    .row-sub { display: block; font-size: 0.82rem; color: var(--muted); margin-top: 4px; }
    .detail-pane { min-width: 0; }
    .empty { padding: 32px; border: 2px dashed var(--line); border-radius: var(--radius); color: var(--muted); text-align: center; }
    @media (max-width: 900px) { .inbox-layout { grid-template-columns: minmax(0, 1fr); } }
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
