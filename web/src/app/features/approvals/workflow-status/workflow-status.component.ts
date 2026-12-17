import { Component, OnInit, inject, signal } from '@angular/core';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { WorkflowRunDto } from '../../../core/approvals/approval.models';
import { ApprovalsService } from '../../../core/approvals/approvals.service';
import { I18nService } from '../../../core/i18n/i18n.service';

@Component({
  selector: 'app-workflow-status',
  standalone: true,
  imports: [RouterLink],
  template: `
    <div class="workflow-page">
      <a routerLink="/approvals">{{ i18n.t('approvals.backToInbox') }}</a>
      <h1>{{ i18n.t('approvals.workflowTitle') }}</h1>
      @if (loading()) {
        <p>{{ i18n.t('approvals.loading') }}</p>
      } @else if (!run()) {
        <p>{{ i18n.t('approvals.workflowNotFound') }}</p>
      } @else {
        <div class="run-meta">
          <span><strong>ID:</strong> {{ run()!.id }}</span>
          <span><strong>{{ i18n.t('approvals.status') }}:</strong> {{ run()!.status }}</span>
          <span><strong>{{ i18n.t('approvals.requester') }}:</strong> {{ run()!.requesterPrincipal }}</span>
        </div>
        <h2>{{ i18n.t('approvals.stepsHeading') }}</h2>
        <ol class="steps-list">
          @for (step of run()!.steps; track step.id) {
            <li>
              <strong>#{{ step.ordinal }} {{ step.stepName }}</strong> — {{ step.status }}
              <pre>{{ step.summaryJson }}</pre>
            </li>
          }
        </ol>
      }
    </div>
  `,
  styles: `
    .workflow-page { padding: 16px; max-width: 820px; margin: 0 auto; }
    .run-meta { display: flex; gap: 16px; flex-wrap: wrap; margin: 12px 0; }
    .steps-list pre { background: #f6f8fa; padding: 8px; border-radius: 6px; font-size: 0.8rem; }
  `,
})
export class WorkflowStatusComponent implements OnInit {
  private readonly route = inject(ActivatedRoute);
  private readonly approvalsService = inject(ApprovalsService);
  protected readonly i18n = inject(I18nService);

  protected readonly run = signal<WorkflowRunDto | null>(null);
  protected readonly loading = signal(true);

  ngOnInit(): void {
    const id = this.route.snapshot.paramMap.get('id');
    if (!id) {
      this.loading.set(false);
      return;
    }

    this.approvalsService.getWorkflowRun(id).subscribe({
      next: (r) => {
        this.run.set(r);
        this.loading.set(false);
      },
      error: () => {
        this.loading.set(false);
      },
    });
  }
}
