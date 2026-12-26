import { CommonModule } from '@angular/common';
import { HttpErrorResponse } from '@angular/common/http';
import { Component, computed, inject, OnInit, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { AuthService } from '../../core/auth/auth.service';
import { DataSubjectRequestResponse } from './data-subject-requests.models';
import { DataSubjectRequestsService } from './data-subject-requests.service';

@Component({
  selector: 'app-data-subject-requests',
  standalone: true,
  imports: [CommonModule, FormsModule],
  template: `
    <section class="dsr-page">
      <header class="dsr-header">
        <div>
          <h1>Privacy &amp; Data Subject Requests</h1>
          <p class="subtitle">
            Export or delete your personal data under GDPR. Requests run asynchronously; refresh to check progress.
          </p>
        </div>
        <button
          type="button"
          class="secondary-btn"
          [disabled]="loading()"
          (click)="loadRequests()"
          data-testid="dsr-refresh-btn">
          {{ loading() ? 'Refreshing...' : 'Refresh' }}
        </button>
      </header>

      <div aria-live="polite" class="live-region">
        @if (statusMessage()) {
          <p class="status-banner" role="status" data-testid="dsr-status">{{ statusMessage() }}</p>
        }
      </div>

      <div aria-live="assertive" class="live-region">
        @if (errorMessage()) {
          <p class="error-banner" role="alert" data-testid="dsr-error">{{ errorMessage() }}</p>
        }
      </div>

      <section class="card" aria-labelledby="self-service-heading">
        <h2 id="self-service-heading">My Data</h2>

        <div class="field-row">
          <label for="dsr-reason">Reason (optional)</label>
          <input
            id="dsr-reason"
            type="text"
            [(ngModel)]="selfReason"
            name="selfReason"
            placeholder="Optional reason for audit/compliance records"
            data-testid="dsr-self-reason" />
        </div>

        <div class="actions-row">
          <button
            type="button"
            class="primary-btn"
            [disabled]="submitting()"
            (click)="requestSelfExport()"
            data-testid="dsr-export-btn">
            Request my data export
          </button>

          <button
            type="button"
            class="danger-btn"
            [disabled]="submitting()"
            (click)="openDeleteConfirm(null)"
            data-testid="dsr-delete-btn">
            Delete my data
          </button>
        </div>

        @if (confirmDeleteTarget() !== undefined) {
          <div
            class="confirm-box"
            role="region"
            aria-labelledby="dsr-delete-confirm-heading"
            data-testid="dsr-delete-confirm">
            <h3 id="dsr-delete-confirm-heading">
              @if (confirmDeleteTarget()) {
                Confirm data deletion for subject "{{ confirmDeleteTarget() }}"
              } @else {
                Confirm permanent deletion of your data
              }
            </h3>
            <ul class="scope-list">
              <li><strong>Deleted:</strong> Conversations, messages, feedback, and non-evidential approval/workflow records.</li>
              <li><strong>Redacted:</strong> Personal data fields in derived document metadata and search projections.</li>
              <li><strong>Pseudonymized:</strong> Actor identity on retained workflow/approval evidence records.</li>
              <li><strong>Retained:</strong> Original documents in blob storage per retention policy; audit hash-chain entries are kept with matching payloads tombstoned.</li>
            </ul>

            <div class="field-row">
              <label for="dsr-confirm-input">Type <code>DELETE</code> to confirm</label>
              <input
                id="dsr-confirm-input"
                type="text"
                [(ngModel)]="deleteConfirmText"
                name="deleteConfirmText"
                autocomplete="off"
                placeholder="Type DELETE"
                data-testid="dsr-delete-confirm-input" />
            </div>

            <div class="actions-row">
              <button
                type="button"
                class="danger-btn"
                [disabled]="submitting() || deleteConfirmText.trim() !== 'DELETE'"
                (click)="confirmDelete()"
                data-testid="dsr-delete-confirm-submit">
                Confirm data deletion
              </button>
              <button
                type="button"
                class="secondary-btn"
                [disabled]="submitting()"
                (click)="cancelDeleteConfirm()"
                data-testid="dsr-delete-confirm-cancel">
                Cancel
              </button>
            </div>
          </div>
        }
      </section>

      @if (isAdmin()) {
        <section class="card admin-card" aria-labelledby="admin-dsr-heading" data-testid="dsr-admin-section">
          <h2 id="admin-dsr-heading">Admin: Act on Behalf of a Subject</h2>
          <p class="audit-note" data-testid="dsr-admin-audit-note">
            Admin actions on behalf of another user are recorded in the immutable audit log.
          </p>

          <div class="admin-grid">
            <div class="field-row">
              <label for="admin-subject-id">Target subject ID</label>
              <input
                id="admin-subject-id"
                type="text"
                [(ngModel)]="adminSubjectId"
                name="adminSubjectId"
                placeholder="e.g. user-123"
                data-testid="dsr-admin-subject-input" />
            </div>

            <div class="field-row">
              <label for="admin-reason">Reason (optional)</label>
              <input
                id="admin-reason"
                type="text"
                [(ngModel)]="adminReason"
                name="adminReason"
                placeholder="Ticket or compliance reference"
                data-testid="dsr-admin-reason" />
            </div>
          </div>

          <div class="actions-row">
            <button
              type="button"
              class="secondary-btn"
              [disabled]="loading() || !adminSubjectId.trim()"
              (click)="loadAdminSubjectRequests()"
              data-testid="dsr-admin-load-btn">
              Load subject requests
            </button>
            <button
              type="button"
              class="primary-btn"
              [disabled]="submitting() || !adminSubjectId.trim()"
              (click)="requestAdminExport()"
              data-testid="dsr-admin-export-btn">
              Request export for subject
            </button>
            <button
              type="button"
              class="danger-btn"
              [disabled]="submitting() || !adminSubjectId.trim()"
              (click)="openDeleteConfirm(adminSubjectId.trim())"
              data-testid="dsr-admin-delete-btn">
              Delete subject data
            </button>
          </div>
        </section>
      }

      <section class="card" aria-labelledby="requests-heading">
        <div class="list-header">
          <h2 id="requests-heading">
            @if (activeSubjectFilter()) {
              Requests for {{ activeSubjectFilter() }}
            } @else {
              My Requests
            }
          </h2>
          @if (hasInProgress()) {
            <span class="inprogress-hint" data-testid="dsr-inprogress-hint">
              One or more requests are in progress. Click Refresh to check status.
            </span>
          }
        </div>

        @if (loading()) {
          <p data-testid="dsr-loading">Loading requests...</p>
        } @else if (requests().length === 0) {
          <p class="empty-state" data-testid="dsr-empty">No data subject requests found.</p>
        } @else {
          <table class="dsr-table" data-testid="dsr-table">
            <thead>
              <tr>
                <th>Type</th>
                <th>Subject</th>
                <th>Status</th>
                <th>Requested</th>
                <th>Completed Steps</th>
                <th>Actions</th>
              </tr>
            </thead>
            <tbody>
              @for (req of requests(); track req.id) {
                <tr [attr.data-testid]="'dsr-row-' + req.id">
                  <td>{{ req.type }}</td>
                  <td>{{ req.subjectId }}</td>
                  <td>
                    <span
                      class="status-badge"
                      [class.pending]="req.status === 'Pending'"
                      [class.inprogress]="req.status === 'InProgress'"
                      [class.completed]="req.status === 'Completed'"
                      [class.failed]="req.status === 'Failed'"
                      [attr.data-testid]="'dsr-status-badge-' + req.id">
                      {{ req.status }}
                    </span>
                    @if (req.failureReason) {
                      <div class="failure-reason">{{ req.failureReason }}</div>
                    }
                  </td>
                  <td>
                    <div>{{ req.requestedAtUtc }}</div>
                    @if (req.completedAtUtc) {
                      <div class="sub-meta">Completed: {{ req.completedAtUtc }}</div>
                    }
                  </td>
                  <td>
                    @if (req.completedSteps.length > 0) {
                      <ul class="steps-list">
                        @for (step of req.completedSteps; track step) {
                          <li>{{ step }}</li>
                        }
                      </ul>
                    } @else {
                      <span class="sub-meta">—</span>
                    }
                  </td>
                  <td>
                    @if (req.type === 'Export' && req.status === 'Completed') {
                      <button
                        type="button"
                        class="primary-btn small-btn"
                        (click)="downloadExport(req.id)"
                        [attr.data-testid]="'dsr-download-' + req.id">
                        Download export
                      </button>
                    } @else {
                      <span class="sub-meta">—</span>
                    }
                  </td>
                </tr>
              }
            </tbody>
          </table>
        }
      </section>
    </section>
  `,
  styles: [`
    .dsr-page { padding: 1.5rem; max-width: 1100px; margin: 0 auto; display: flex; flex-direction: column; gap: 1rem; }
    .dsr-header { display: flex; justify-content: space-between; align-items: flex-start; gap: 1rem; }
    .dsr-header h1 { margin: 0 0 0.25rem; font-size: 1.5rem; }
    .subtitle { margin: 0; color: #475569; font-size: 0.92rem; }
    .card { border: 1px solid #e2e8f0; border-radius: 8px; padding: 1rem 1.25rem; background: #fff; }
    .card h2 { margin: 0 0 0.75rem; font-size: 1.15rem; }
    .admin-card { border-color: #cbd5e1; background: #f8fafc; }
    .audit-note { margin: 0 0 0.75rem; font-size: 0.88rem; color: #334155; font-weight: 500; }
    .field-row { display: flex; flex-direction: column; gap: 0.25rem; margin-bottom: 0.75rem; }
    .field-row label { font-size: 0.88rem; font-weight: 600; color: #1e293b; }
    .field-row input { padding: 0.45rem 0.6rem; border: 1px solid #cbd5e1; border-radius: 6px; font-size: 0.92rem; }
    .admin-grid { display: grid; grid-template-columns: repeat(auto-fit, minmax(220px, 1fr)); gap: 0.75rem; }
    .actions-row { display: flex; flex-wrap: wrap; gap: 0.6rem; align-items: center; }
    .primary-btn, .secondary-btn, .danger-btn { padding: 0.45rem 0.9rem; border-radius: 6px; border: 1px solid transparent; font-size: 0.9rem; font-weight: 600; cursor: pointer; }
    .primary-btn { background: #0f172a; color: #fff; }
    .secondary-btn { background: #f1f5f9; color: #0f172a; border-color: #cbd5e1; }
    .danger-btn { background: #b91c1c; color: #fff; }
    .small-btn { padding: 0.3rem 0.65rem; font-size: 0.82rem; }
    button:disabled { opacity: 0.55; cursor: not-allowed; }
    .confirm-box { margin-top: 1rem; padding: 1rem; border: 1px solid #fecaca; background: #fef2f2; border-radius: 6px; }
    .confirm-box h3 { margin: 0 0 0.5rem; font-size: 1rem; color: #991b1b; }
    .scope-list { margin: 0 0 0.75rem; padding-left: 1.25rem; font-size: 0.88rem; color: #334155; }
    .scope-list li { margin-bottom: 0.25rem; }
    .status-banner { padding: 0.6rem 0.85rem; border-radius: 6px; background: #dcfce7; color: #166534; margin: 0; font-size: 0.9rem; }
    .error-banner { padding: 0.6rem 0.85rem; border-radius: 6px; background: #fee2e2; color: #991b1b; margin: 0; font-size: 0.9rem; }
    .list-header { display: flex; justify-content: space-between; align-items: center; flex-wrap: wrap; gap: 0.5rem; margin-bottom: 0.5rem; }
    .list-header h2 { margin: 0; }
    .inprogress-hint { font-size: 0.85rem; color: #92400e; background: #fef3c7; padding: 0.25rem 0.6rem; border-radius: 4px; }
    .dsr-table { width: 100%; border-collapse: collapse; font-size: 0.88rem; }
    .dsr-table th, .dsr-table td { border-bottom: 1px solid #e2e8f0; padding: 0.55rem 0.5rem; text-align: left; vertical-align: top; }
    .status-badge { display: inline-block; padding: 0.15rem 0.5rem; border-radius: 4px; font-size: 0.8rem; font-weight: 600; }
    .status-badge.pending { background: #e2e8f0; color: #334155; }
    .status-badge.inprogress { background: #fef3c7; color: #92400e; }
    .status-badge.completed { background: #dcfce7; color: #166534; }
    .status-badge.failed { background: #fee2e2; color: #991b1b; }
    .failure-reason { margin-top: 0.25rem; font-size: 0.8rem; color: #991b1b; }
    .sub-meta { font-size: 0.8rem; color: #64748b; }
    .steps-list { margin: 0; padding-left: 1.1rem; font-size: 0.82rem; }
    .empty-state { color: #64748b; margin: 0.5rem 0 0; }
  `],
})
export class DataSubjectRequestsComponent implements OnInit {
  private readonly dsrService = inject(DataSubjectRequestsService);
  private readonly auth = inject(AuthService);

  protected readonly requests = signal<DataSubjectRequestResponse[]>([]);
  protected readonly loading = signal(false);
  protected readonly submitting = signal(false);
  protected readonly statusMessage = signal<string | null>(null);
  protected readonly errorMessage = signal<string | null>(null);
  protected readonly activeSubjectFilter = signal<string | null>(null);

  // undefined = closed, null = self-delete, string = admin target subjectId
  protected readonly confirmDeleteTarget = signal<string | null | undefined>(undefined);

  protected readonly isAdmin = computed(() => this.auth.hasAnyRole(['Admin']));
  protected readonly hasInProgress = computed(() =>
    this.requests().some((r) => r.status === 'Pending' || r.status === 'InProgress'),
  );

  protected selfReason = '';
  protected adminSubjectId = '';
  protected adminReason = '';
  protected deleteConfirmText = '';

  ngOnInit(): void {
    this.loadRequests();
  }

  protected loadRequests(subjectId: string | null = this.activeSubjectFilter()): void {
    this.loading.set(true);
    this.errorMessage.set(null);

    this.dsrService.list(subjectId).subscribe({
      next: (rows) => {
        this.requests.set(rows);
        this.loading.set(false);
      },
      error: (err: unknown) => {
        this.loading.set(false);
        this.errorMessage.set(this.formatError(err));
      },
    });
  }

  protected loadAdminSubjectRequests(): void {
    const target = this.adminSubjectId.trim();
    if (!target) {
      return;
    }
    this.activeSubjectFilter.set(target);
    this.statusMessage.set(null);
    this.loadRequests(target);
  }

  protected requestSelfExport(): void {
    this.submitRequest('Export', null, this.selfReason);
  }

  protected requestAdminExport(): void {
    const target = this.adminSubjectId.trim();
    if (!target) {
      return;
    }
    this.activeSubjectFilter.set(target);
    this.submitRequest('Export', target, this.adminReason);
  }

  protected openDeleteConfirm(targetSubjectId: string | null): void {
    this.errorMessage.set(null);
    this.statusMessage.set(null);
    this.deleteConfirmText = '';
    this.confirmDeleteTarget.set(targetSubjectId);
  }

  protected cancelDeleteConfirm(): void {
    this.confirmDeleteTarget.set(undefined);
    this.deleteConfirmText = '';
  }

  protected confirmDelete(): void {
    const target = this.confirmDeleteTarget();
    if (target === undefined || this.deleteConfirmText.trim() !== 'DELETE') {
      return;
    }

    const reason = target ? this.adminReason : this.selfReason;
    if (target) {
      this.activeSubjectFilter.set(target);
    }
    this.confirmDeleteTarget.set(undefined);
    this.deleteConfirmText = '';
    this.submitRequest('Delete', target, reason);
  }

  protected downloadExport(id: string): void {
    this.errorMessage.set(null);
    this.statusMessage.set(null);

    this.dsrService.downloadExport(id).subscribe({
      next: (blob) => {
        const url = URL.createObjectURL(blob);
        const a = document.createElement('a');
        a.href = url;
        a.download = `hemou-dsr-export-${id}.json`;
        a.click();
        URL.revokeObjectURL(url);
        this.statusMessage.set(`Downloaded export ${id}.`);
      },
      error: (err: unknown) => {
        this.errorMessage.set(this.formatError(err));
      },
    });
  }

  private submitRequest(type: 'Export' | 'Delete', subjectId: string | null, rawReason: string): void {
    this.submitting.set(true);
    this.errorMessage.set(null);
    this.statusMessage.set(null);

    const reason = rawReason.trim() ? rawReason.trim() : null;

    this.dsrService.create({ type, subjectId, reason }).subscribe({
      next: (created) => {
        this.submitting.set(false);
        this.requests.update((prev) => [created, ...prev.filter((r) => r.id !== created.id)]);
        this.statusMessage.set(`${type} request submitted (${created.status}).`);
      },
      error: (err: unknown) => {
        this.submitting.set(false);
        this.errorMessage.set(this.formatError(err));
      },
    });
  }

  private formatError(err: unknown): string {
    if (err instanceof HttpErrorResponse) {
      switch (err.status) {
        case 400:
          return 'Invalid request (400). Check the input values and try again.';
        case 403:
          return 'Access denied (403): You are not authorized to access or submit requests for this subject.';
        case 404:
          return 'Not found (404): The requested data subject request or export could not be found.';
        case 409:
          return 'Export not ready (409): This export has not completed yet. Refresh and try again once completed.';
        case 410:
          return 'Export expired (410): This export has expired and is no longer available. Submit a new export request.';
        default:
          return `Request failed (HTTP ${err.status || 'unknown'}). Please try again.`;
      }
    }
    return 'An unexpected error occurred while processing the request.';
  }
}
