import { CommonModule } from '@angular/common';
import { Component, inject, OnInit, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { AdminApiService } from './admin-api.service';
import { AdminSettingsDto, extractAdminApiError } from './admin.models';

@Component({
  selector: 'app-settings-admin',
  standalone: true,
  imports: [CommonModule, FormsModule],
  template: `
    <section class="admin-section">
      <h2>System Settings</h2>

      @if (error()) {
        <p class="error-banner" role="alert" data-testid="settings-error">{{ error() }}</p>
      }
      @if (statusMessage()) {
        <p class="success-banner" role="status" data-testid="settings-status">{{ statusMessage() }}</p>
      }

      @if (loading()) {
        <p>Loading settings...</p>
      } @else {
        <form class="surface admin-form" (ngSubmit)="save()" data-testid="settings-form">
          <div class="form-row">
            <label class="checkbox-label">
              <input type="checkbox" [(ngModel)]="ocrEnabled" name="ocrEnabled" data-testid="settings-ocr-enabled" />
              OCR Enabled
            </label>
            <label>
              OCR Languages (comma-separated)
              <input type="text" [(ngModel)]="ocrLanguagesText" name="ocrLanguages" data-testid="settings-ocr-langs" />
            </label>
            <label>
              Max Upload Bytes
              <input type="number" [(ngModel)]="maxUploadBytes" name="maxUploadBytes" min="1" required data-testid="settings-max-upload" />
            </label>
            <label>
              Worker Timeout (seconds)
              <input type="number" [(ngModel)]="workerTimeoutSeconds" name="workerTimeoutSeconds" min="1" required data-testid="settings-worker-timeout" />
            </label>
            <label>
              Worker Memory (MB)
              <input type="number" [(ngModel)]="workerMemoryMb" name="workerMemoryMb" min="64" required data-testid="settings-worker-memory" />
            </label>
            <label class="checkbox-label">
              <input type="checkbox" [(ngModel)]="retrievalCacheEnabled" name="retrievalCacheEnabled" data-testid="settings-cache-enabled" />
              Retrieval Cache Enabled
            </label>
            <label>
              Retrieval Cache TTL (seconds)
              <input type="number" [(ngModel)]="retrievalCacheTtlSeconds" name="retrievalCacheTtlSeconds" min="0" required data-testid="settings-cache-ttl" />
            </label>
          </div>
          <button type="submit" class="btn primary" [disabled]="saving()" data-testid="settings-save-btn">
            {{ saving() ? 'Saving...' : 'Save Settings' }}
          </button>
        </form>
      }
    </section>
  `,
  styleUrls: ['./admin-section.css'],
})
export class SettingsAdminComponent implements OnInit {
  private readonly adminApi = inject(AdminApiService);

  protected readonly loading = signal(false);
  protected readonly saving = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly statusMessage = signal<string | null>(null);

  protected ocrEnabled = false;
  protected ocrLanguagesText = 'eng';
  protected maxUploadBytes = 52428800;
  protected workerTimeoutSeconds = 60;
  protected workerMemoryMb = 512;
  protected retrievalCacheEnabled = true;
  protected retrievalCacheTtlSeconds = 60;

  ngOnInit(): void {
    this.load();
  }

  protected load(): void {
    this.loading.set(true);
    this.error.set(null);
    this.adminApi.getSettings().subscribe({
      next: (s) => {
        this.applySettings(s);
        this.loading.set(false);
      },
      error: (err) => {
        this.error.set(extractAdminApiError(err, 'Failed to load settings.'));
        this.loading.set(false);
      },
    });
  }

  protected save(): void {
    this.error.set(null);
    this.statusMessage.set(null);

    const ocrLanguages = this.ocrLanguagesText
      .split(',')
      .map((l) => l.trim())
      .filter((l) => l.length > 0);

    if (this.ocrEnabled && ocrLanguages.length === 0) {
      this.error.set('At least one OCR language is required when OCR is enabled.');
      return;
    }
    if (this.maxUploadBytes <= 0 || this.workerTimeoutSeconds <= 0 || this.workerMemoryMb < 64) {
      this.error.set('Upload bytes, worker timeout, and worker memory (>= 64 MB) must be positive.');
      return;
    }
    if (this.retrievalCacheTtlSeconds < 0) {
      this.error.set('Retrieval cache TTL must be >= 0.');
      return;
    }

    this.saving.set(true);
    this.adminApi
      .updateSettings({
        ocrEnabled: this.ocrEnabled,
        ocrLanguages,
        maxUploadBytes: Number(this.maxUploadBytes),
        workerTimeoutSeconds: Number(this.workerTimeoutSeconds),
        workerMemoryMb: Number(this.workerMemoryMb),
        retrievalCacheEnabled: this.retrievalCacheEnabled,
        retrievalCacheTtlSeconds: Number(this.retrievalCacheTtlSeconds),
      })
      .subscribe({
        next: (saved) => {
          this.applySettings(saved);
          this.statusMessage.set('Settings updated.');
          this.saving.set(false);
        },
        error: (err) => {
          this.error.set(extractAdminApiError(err, 'Failed to save settings.'));
          this.saving.set(false);
        },
      });
  }

  private applySettings(s: AdminSettingsDto): void {
    this.ocrEnabled = s.ocrEnabled;
    this.ocrLanguagesText = s.ocrLanguages.join(', ');
    this.maxUploadBytes = s.maxUploadBytes;
    this.workerTimeoutSeconds = s.workerTimeoutSeconds;
    this.workerMemoryMb = s.workerMemoryMb;
    this.retrievalCacheEnabled = s.retrievalCacheEnabled;
    this.retrievalCacheTtlSeconds = s.retrievalCacheTtlSeconds;
  }
}
