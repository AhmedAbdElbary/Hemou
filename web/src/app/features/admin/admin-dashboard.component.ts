import { CommonModule } from '@angular/common';
import { Component, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { AdminApiService } from './admin-api.service';
import { extractAdminApiError } from './admin.models';
import { FormatsAndTypesAdminComponent } from './formats-and-types-admin.component';
import { JobsAdminComponent } from './jobs-admin.component';
import { ProfilesAndProvidersAdminComponent } from './profiles-and-providers-admin.component';
import { SettingsAdminComponent } from './settings-admin.component';
import { SourcesAdminComponent } from './sources-admin.component';

export type AdminTab = 'sources' | 'jobs' | 'formats-types' | 'profiles-providers' | 'settings';

@Component({
  selector: 'app-admin-dashboard',
  standalone: true,
  imports: [
    CommonModule,
    FormsModule,
    RouterLink,
    SourcesAdminComponent,
    JobsAdminComponent,
    FormatsAndTypesAdminComponent,
    ProfilesAndProvidersAdminComponent,
    SettingsAdminComponent,
  ],
  template: `
    <section class="admin-dashboard">
      <header class="admin-header">
        <div>
          <h1>Administration</h1>
          <p class="subtitle">Manage sources, jobs, formats, document types, templates, index profiles, AI providers, and settings.</p>
        </div>
        <div class="header-links">
          <a routerLink="/audit" class="nav-chip">Audit Log</a>
          <a routerLink="/evaluation" class="nav-chip">Evaluation</a>
        </div>
      </header>

      <div class="reprocess-bar" data-testid="reprocess-bar">
        <span class="reprocess-title">Re-process Documents (US-6):</span>
        <input
          type="text"
          [(ngModel)]="reprocessSource"
          name="reprocessSource"
          placeholder="All sources (or source name)"
          data-testid="reprocess-source-input" />
        <label class="checkbox-label">
          <input type="checkbox" [(ngModel)]="onlyOutdated" name="onlyOutdated" data-testid="reprocess-outdated-input" />
          Only outdated
        </label>
        <button
          type="button"
          class="reprocess-btn"
          [disabled]="reprocessing()"
          (click)="triggerReprocess()"
          data-testid="reprocess-trigger-btn">
          {{ reprocessing() ? 'Queueing...' : 'Re-process Documents' }}
        </button>
      </div>

      @if (reprocessError()) {
        <p class="error-banner" role="alert" data-testid="reprocess-error">{{ reprocessError() }}</p>
      }
      @if (reprocessStatus()) {
        <p class="success-banner" role="status" data-testid="reprocess-status">{{ reprocessStatus() }}</p>
      }

      <nav class="admin-tabs" aria-label="Admin sections">
        <button type="button" [class.active]="activeTab() === 'sources'" (click)="activeTab.set('sources')" data-testid="tab-sources">
          Sources
        </button>
        <button type="button" [class.active]="activeTab() === 'jobs'" (click)="activeTab.set('jobs')" data-testid="tab-jobs">
          Jobs & DLQ
        </button>
        <button type="button" [class.active]="activeTab() === 'formats-types'" (click)="activeTab.set('formats-types')" data-testid="tab-formats-types">
          Formats, Types & Templates
        </button>
        <button type="button" [class.active]="activeTab() === 'profiles-providers'" (click)="activeTab.set('profiles-providers')" data-testid="tab-profiles-providers">
          Profiles & AI Providers
        </button>
        <button type="button" [class.active]="activeTab() === 'settings'" (click)="activeTab.set('settings')" data-testid="tab-settings">
          Settings
        </button>
      </nav>

      <div class="admin-content">
        @switch (activeTab()) {
          @case ('sources') { <app-sources-admin /> }
          @case ('jobs') { <app-jobs-admin /> }
          @case ('formats-types') { <app-formats-and-types-admin /> }
          @case ('profiles-providers') { <app-profiles-and-providers-admin /> }
          @case ('settings') { <app-settings-admin /> }
        }
      </div>
    </section>
  `,
  styles: [`
    .admin-dashboard { padding: 1.5rem; display: flex; flex-direction: column; gap: 1rem; }
    .admin-header { display: flex; justify-content: space-between; align-items: flex-start; gap: 1rem; flex-wrap: wrap; }
    .admin-header h1 { margin: 0; }
    .subtitle { margin: 0.25rem 0 0; color: #475569; font-size: 0.9rem; }
    .header-links { display: flex; gap: 0.5rem; }
    .nav-chip { padding: 0.35rem 0.75rem; border: 1px solid #cbd5e1; border-radius: 4px; text-decoration: none; color: #1e293b; font-size: 0.85rem; }
    .reprocess-bar { display: flex; flex-wrap: wrap; align-items: center; gap: 0.75rem; padding: 0.75rem 1rem; background: #eff6ff; border: 1px solid #bfdbfe; border-radius: 6px; }
    .reprocess-title { font-weight: 600; font-size: 0.9rem; }
    .checkbox-label { display: flex; align-items: center; gap: 0.35rem; font-size: 0.85rem; }
    .reprocess-btn { padding: 0.4rem 0.85rem; background: #1d4ed8; color: #fff; border: none; border-radius: 4px; cursor: pointer; font-weight: 500; }
    .reprocess-btn:disabled { opacity: 0.6; cursor: not-allowed; }
    .admin-tabs { display: flex; flex-wrap: wrap; gap: 0.5rem; border-bottom: 1px solid #e2e8f0; padding-bottom: 0.5rem; }
    .admin-tabs button { padding: 0.45rem 0.9rem; border: 1px solid #cbd5e1; background: #fff; border-radius: 4px; cursor: pointer; }
    .admin-tabs button.active { background: #0f172a; color: #fff; border-color: #0f172a; }
    .error-banner { padding: 0.5rem 0.75rem; background: #fee2e2; color: #991b1b; border-radius: 4px; margin: 0; }
    .success-banner { padding: 0.5rem 0.75rem; background: #dcfce7; color: #166534; border-radius: 4px; margin: 0; }
  `],
})
export class AdminDashboardComponent {
  private readonly adminApi = inject(AdminApiService);

  protected readonly activeTab = signal<AdminTab>('sources');
  protected readonly reprocessing = signal(false);
  protected readonly reprocessStatus = signal<string | null>(null);
  protected readonly reprocessError = signal<string | null>(null);

  protected reprocessSource = '';
  protected onlyOutdated = true;

  protected triggerReprocess(): void {
    this.reprocessError.set(null);
    this.reprocessStatus.set(null);
    this.reprocessing.set(true);

    const source = this.reprocessSource.trim() || null;
    this.adminApi.reprocess({ source, onlyOutdated: this.onlyOutdated }).subscribe({
      next: (res) => {
        const count = res.queuedJobIds.length;
        const preview = res.queuedJobIds.slice(0, 3).join(', ');
        this.reprocessStatus.set(
          count > 0
            ? `Queued ${count} reprocess job(s): ${preview}`
            : 'Reprocess accepted (no outdated documents matched).',
        );
        this.reprocessing.set(false);
      },
      error: (err) => {
        this.reprocessError.set(extractAdminApiError(err, 'Failed to trigger reprocess.'));
        this.reprocessing.set(false);
      },
    });
  }
}
