import { CommonModule } from '@angular/common';
import { Component, inject, OnInit, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { AdminApiService } from './admin-api.service';
import { AdminJobDto, extractAdminApiError } from './admin.models';

@Component({
  selector: 'app-jobs-admin',
  standalone: true,
  imports: [CommonModule, FormsModule],
  template: `
    <section class="admin-section">
      <h2>Ingestion Jobs & Dead-Letter Queue</h2>

      @if (error()) {
        <p class="error-banner" role="alert" data-testid="jobs-error">{{ error() }}</p>
      }
      @if (statusMessage()) {
        <p class="success-banner" role="status" data-testid="jobs-status">{{ statusMessage() }}</p>
      }

      <form class="filters" (ngSubmit)="load()">
        <select [(ngModel)]="statusFilter" name="statusFilter" aria-label="Status filter" data-testid="jobs-status-filter">
          <option value="">All statuses</option>
          <option value="Queued">Queued</option>
          <option value="Running">Running</option>
          <option value="Completed">Completed</option>
          <option value="Failed">Failed</option>
          <option value="DeadLettered">DeadLettered</option>
        </select>
        <input
          type="text"
          [(ngModel)]="sourceFilter"
          name="sourceFilter"
          placeholder="Filter by source"
          data-testid="jobs-source-filter" />
        <button type="submit" data-testid="jobs-filter-btn">Filter</button>
      </form>

      @if (loading()) {
        <p>Loading jobs...</p>
      } @else {
        <p class="count-meta" data-testid="jobs-total">Total jobs: {{ totalCount() }}</p>
        <table class="admin-table" data-testid="jobs-table">
          <thead>
            <tr>
              <th>ID</th>
              <th>Source</th>
              <th>Kind</th>
              <th>Status</th>
              <th>Retries</th>
              <th>Discovered / Processed / Failed</th>
              <th>Error</th>
              <th>Actions</th>
            </tr>
          </thead>
          <tbody>
            @for (job of jobs(); track job.id) {
              <tr [class.dead-letter]="job.status === 'DeadLettered'">
                <td class="mono">{{ job.id | slice:0:8 }}</td>
                <td>{{ job.source }}</td>
                <td>{{ job.kind }}</td>
                <td>
                  <span class="status-badge" [class.dead]="job.status === 'DeadLettered'" [class.failed]="job.status === 'Failed'">
                    {{ job.status }}
                  </span>
                </td>
                <td>{{ job.retryCount }}</td>
                <td>{{ job.discovered }} / {{ job.processed }} / {{ job.failed }}</td>
                <td>{{ job.errorMessage || '-' }}</td>
                <td>
                  @if (canRetry(job)) {
                    <button
                      type="button"
                      [disabled]="retryingId() === job.id"
                      (click)="retry(job)"
                      [attr.data-testid]="'job-retry-' + job.id">
                      {{ retryingId() === job.id ? 'Retrying...' : 'Retry' }}
                    </button>
                  }
                </td>
              </tr>
            }
          </tbody>
        </table>
      }
    </section>
  `,
  styles: [`
    .admin-section { display: flex; flex-direction: column; gap: 0.75rem; }
    .filters { display: flex; flex-wrap: wrap; gap: 0.5rem; }
    .count-meta { font-size: 0.85rem; color: #475569; margin: 0; }
    .admin-table { width: 100%; border-collapse: collapse; font-size: 0.9rem; }
    .admin-table th, .admin-table td { border-bottom: 1px solid #e2e8f0; padding: 0.5rem; text-align: left; }
    .mono { font-family: monospace; }
    .dead-letter { background: #fef2f2; }
    .status-badge { padding: 0.15rem 0.45rem; border-radius: 4px; font-size: 0.8rem; background: #e2e8f0; }
    .status-badge.dead { background: #fee2e2; color: #991b1b; font-weight: 600; }
    .status-badge.failed { background: #fef3c7; color: #92400e; font-weight: 600; }
    .error-banner { padding: 0.5rem 0.75rem; background: #fee2e2; color: #991b1b; border-radius: 4px; }
    .success-banner { padding: 0.5rem 0.75rem; background: #dcfce7; color: #166534; border-radius: 4px; }
  `],
})
export class JobsAdminComponent implements OnInit {
  private readonly adminApi = inject(AdminApiService);

  protected readonly jobs = signal<AdminJobDto[]>([]);
  protected readonly totalCount = signal(0);
  protected readonly loading = signal(false);
  protected readonly retryingId = signal<string | null>(null);
  protected readonly error = signal<string | null>(null);
  protected readonly statusMessage = signal<string | null>(null);

  protected statusFilter = '';
  protected sourceFilter = '';

  ngOnInit(): void {
    this.load();
  }

  protected load(): void {
    this.loading.set(true);
    this.error.set(null);
    this.adminApi
      .listJobs({
        status: this.statusFilter || undefined,
        source: this.sourceFilter.trim() || undefined,
        limit: 50,
        offset: 0,
      })
      .subscribe({
        next: (res) => {
          this.jobs.set(res.items);
          this.totalCount.set(res.totalCount);
          this.loading.set(false);
        },
        error: (err) => {
          this.error.set(extractAdminApiError(err, 'Failed to load jobs.'));
          this.loading.set(false);
        },
      });
  }

  protected canRetry(job: AdminJobDto): boolean {
    return job.status === 'Failed' || job.status === 'DeadLettered';
  }

  protected retry(job: AdminJobDto): void {
    this.error.set(null);
    this.statusMessage.set(null);
    this.retryingId.set(job.id);
    this.adminApi.retryJob(job.id).subscribe({
      next: (updated) => {
        this.jobs.update((list) => list.map((j) => (j.id === updated.id ? updated : j)));
        this.statusMessage.set(`Job ${updated.id.slice(0, 8)} re-queued (${updated.status}).`);
        this.retryingId.set(null);
      },
      error: (err) => {
        this.error.set(extractAdminApiError(err, 'Failed to retry job.'));
        this.retryingId.set(null);
      },
    });
  }
}
