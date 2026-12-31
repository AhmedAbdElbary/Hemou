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
    <section class="workspace admin-dashboard">
      <header class="page-heading">
        <div>
          <h1>Administration</h1>
          <p>Manage ingestion, document types, index profiles and AI providers.</p>
        </div>
        <div class="header-links">
          <a routerLink="/audit" class="btn">Audit Log</a>
          <a routerLink="/evaluation" class="btn">Evaluation</a>
        </div>
      </header>

      <div class="surface reprocess-bar" data-testid="reprocess-bar">
        <label class="reprocess-title" for="reprocess-source">Document source</label>
        <input
          id="reprocess-source"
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
          class="btn primary reprocess-btn"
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
        <button type="button" [class.active]="activeTab() === 'sources'" [attr.aria-current]="activeTab() === 'sources' ? 'true' : null" (click)="activeTab.set('sources')" data-testid="tab-sources">
          Sources
        </button>
        <button type="button" [class.active]="activeTab() === 'jobs'" [attr.aria-current]="activeTab() === 'jobs' ? 'true' : null" (click)="activeTab.set('jobs')" data-testid="tab-jobs">
          Jobs & DLQ
        </button>
        <button type="button" [class.active]="activeTab() === 'formats-types'" [attr.aria-current]="activeTab() === 'formats-types' ? 'true' : null" (click)="activeTab.set('formats-types')" data-testid="tab-formats-types">
          Formats, Types & Templates
        </button>
        <button type="button" [class.active]="activeTab() === 'profiles-providers'" [attr.aria-current]="activeTab() === 'profiles-providers' ? 'true' : null" (click)="activeTab.set('profiles-providers')" data-testid="tab-profiles-providers">
          Profiles & AI Providers
        </button>
        <button type="button" [class.active]="activeTab() === 'settings'" [attr.aria-current]="activeTab() === 'settings' ? 'true' : null" (click)="activeTab.set('settings')" data-testid="tab-settings">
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
    .admin-dashboard { display: flex; flex-direction: column; gap: var(--section-gap); }
    .page-heading { margin-bottom: 0; }
    .header-links { display: flex; flex-wrap: wrap; gap: 8px; }
    .reprocess-bar { display: flex; flex-wrap: wrap; align-items: center; gap: 12px 16px; padding: var(--panel-pad); border-left: 4px solid var(--accent); }
    .reprocess-bar input[type='text'] { flex: 1 1 220px; min-width: 0; max-width: 360px; }
    .reprocess-title { font-weight: 700; font-size: 0.9rem; }
    .checkbox-label { display: flex; align-items: center; gap: 6px; font-size: 0.85rem; }
    .admin-tabs { display: flex; flex-wrap: wrap; gap: 4px; border-bottom: 2px solid var(--line); }
    .admin-tabs button { padding: 10px 12px; border: 0; border-bottom: 3px solid transparent; background: none; color: var(--muted); font: inherit; font-weight: 600; cursor: pointer; }
    .admin-tabs button.active { border-bottom-color: var(--accent); color: var(--ink); }
    .admin-content { min-width: 0; }
    .error-banner, .success-banner { margin: 0; padding: 10px 14px; border-left: 4px solid; border-radius: 8px; }
    .error-banner { background: var(--danger-bg); color: var(--danger); }
    .success-banner { background: var(--success-bg); color: var(--success); }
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
