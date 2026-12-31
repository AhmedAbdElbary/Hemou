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
    <div class="workspace workflow-page">
      <a routerLink="/approvals">{{ i18n.t('approvals.backToInbox') }}</a>
      <header class="page-heading">
        <h1>{{ i18n.t('approvals.workflowTitle') }}</h1>
      </header>
      @if (loading()) {
        <p>{{ i18n.t('approvals.loading') }}</p>
      } @else if (!run()) {
        <p>{{ i18n.t('approvals.workflowNotFound') }}</p>
      } @else {
        <div class="surface run-meta">
          <span><strong>ID:</strong> {{ run()!.id }}</span>
          <span><strong>{{ i18n.t('approvals.status') }}:</strong> {{ run()!.status }}</span>
          <span><strong>{{ i18n.t('approvals.requester') }}:</strong> {{ run()!.requesterPrincipal }}</span>
        </div>
        <h2>{{ i18n.t('approvals.stepsHeading') }}</h2>
        <ol class="steps-list">
          @for (step of run()!.steps; track step.id) {
            <li class="surface">
              <strong>#{{ step.ordinal }} {{ step.stepName }}</strong> — {{ step.status }}
              <pre>{{ step.summaryJson }}</pre>
            </li>
          }
        </ol>
      }
    </div>
  `,
  styles: `
    .workflow-page { max-width: 860px; overflow-wrap: anywhere; }
    .page-heading { margin-top: 16px; }
    .run-meta { display: flex; gap: 8px 20px; flex-wrap: wrap; padding: var(--panel-pad); }
    h2 { font-size: 0.78rem; letter-spacing: 0.08em; text-transform: uppercase; color: var(--muted); margin: 24px 0 10px; }
    .steps-list { list-style: none; margin: 0; padding: 0; display: flex; flex-direction: column; gap: 12px; }
    .steps-list li { padding: 14px 16px; border-left: 4px solid var(--accent); min-width: 0; }
    .steps-list pre { margin: 8px 0 0; background: var(--wash); padding: 10px; border-radius: 8px; font-size: 0.8rem; white-space: pre-wrap; }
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
