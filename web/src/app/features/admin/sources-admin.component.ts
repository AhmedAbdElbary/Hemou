import { CommonModule } from '@angular/common';
import { Component, inject, OnInit, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { AdminApiService } from './admin-api.service';
import { AdminSourceDto, DataClassification, extractAdminApiError } from './admin.models';

@Component({
  selector: 'app-sources-admin',
  standalone: true,
  imports: [CommonModule, FormsModule],
  template: `
    <section class="admin-section">
      <h2>Ingestion Sources</h2>

      @if (error()) {
        <p class="error-banner" role="alert" data-testid="sources-error">{{ error() }}</p>
      }
      @if (statusMessage()) {
        <p class="success-banner" role="status" data-testid="sources-status">{{ statusMessage() }}</p>
      }

      <form class="admin-form" (ngSubmit)="saveSource()" data-testid="source-form">
        <div class="form-row">
          <label>
            Name (kebab/alphanumeric, <= 64)
            <input type="text" [(ngModel)]="name" name="name" maxlength="64" required data-testid="source-name-input" />
          </label>
          <label>
            Kind
            <input type="text" [(ngModel)]="kind" name="kind" required data-testid="source-kind-input" />
          </label>
          <label>
            Root Path
            <input type="text" [(ngModel)]="rootPath" name="rootPath" required data-testid="source-root-input" />
          </label>
          <label>
            Index Profile
            <input type="text" [(ngModel)]="indexProfile" name="indexProfile" required data-testid="source-profile-input" />
          </label>
          <label>
            Allowed Principals (comma-separated)
            <input
              type="text"
              [(ngModel)]="allowedPrincipalsText"
              name="allowedPrincipals"
              placeholder="group:engineering"
              required
              data-testid="source-principals-input" />
          </label>
          <label>
            Data Classification
            <select
              [(ngModel)]="dataClassification"
              name="dataClassification"
              (ngModelChange)="onClassificationChange($event)"
              data-testid="source-classification-select">
              <option value="Public">Public</option>
              <option value="Internal">Internal</option>
              <option value="Confidential">Confidential</option>
              <option value="Restricted">Restricted</option>
            </select>
          </label>
          <label class="checkbox-label">
            <input type="checkbox" [(ngModel)]="enabled" name="enabled" data-testid="source-enabled-input" />
            Enabled
          </label>
          <label class="checkbox-label">
            <input
              type="checkbox"
              [(ngModel)]="allowExternalAiEgress"
              name="allowExternalAiEgress"
              [disabled]="isEgressBlockedByClassification()"
              data-testid="source-egress-toggle" />
            Allow External AI Egress
          </label>
          <label class="checkbox-label">
            <input
              type="checkbox"
              [(ngModel)]="piiRedactionBeforeExternal"
              name="piiRedactionBeforeExternal"
              data-testid="source-pii-redaction-input" />
            <span title="Masks PII and secrets before any external embedding or extraction call. Scanned page images cannot be redacted, so external OCR is disabled for this source while enabled.">
              PII Pre-Redaction
            </span>
          </label>
        </div>
        @if (piiRedactionBeforeExternal) {
          <p class="hint" data-testid="source-pii-ocr-banner">
            PII pre-redaction disables external OCR for this source: scanned pages are processed by the local OCR
            service only (or fail if none is available).
          </p>
        }
        <div class="action-row">
          <button type="submit" [disabled]="saving()" data-testid="source-save-btn">
            {{ saving() ? 'Saving...' : 'Save Source' }}
          </button>
          <button
            type="button"
            [disabled]="savingEgress() || !name.trim()"
            (click)="saveExternalEgress()"
            data-testid="source-save-egress-btn">
            {{ savingEgress() ? 'Saving Egress...' : 'Save Egress Policy' }}
          </button>
        </div>
      </form>

      @if (loading()) {
        <p>Loading sources...</p>
      } @else {
        <table class="admin-table" data-testid="sources-table">
          <thead>
            <tr>
              <th>Name</th>
              <th>Kind</th>
              <th>Root Path</th>
              <th>Index Profile</th>
              <th>Allowed Principals</th>
              <th>Classification</th>
              <th>External Egress</th>
              <th>Enabled</th>
              <th>Actions</th>
            </tr>
          </thead>
          <tbody>
            @for (src of sources(); track src.name) {
              <tr>
                <td>{{ src.name }}</td>
                <td>{{ src.kind }}</td>
                <td>{{ src.rootPath }}</td>
                <td>{{ src.indexProfile }}</td>
                <td>{{ src.allowedPrincipals.join(', ') }}</td>
                <td>{{ src.dataClassification || 'Internal' }}</td>
                <td>{{ src.allowExternalAiEgress ? 'Allowed' : 'Blocked' }}</td>
                <td>{{ src.enabled ? 'Yes' : 'No' }}</td>
                <td>
                  <button type="button" (click)="editSource(src)" data-testid="source-edit-btn">Edit</button>
                </td>
              </tr>
            }
          </tbody>
        </table>
      }
    </section>
  `,
  styles: [`
    .admin-section { display: flex; flex-direction: column; gap: 1rem; }
    .admin-form { border: 1px solid #e2e8f0; border-radius: 6px; padding: 1rem; background: #f8fafc; }
    .form-row { display: grid; grid-template-columns: repeat(auto-fit, minmax(180px, 1fr)); gap: 0.75rem; margin-bottom: 0.75rem; }
    .form-row label { display: flex; flex-direction: column; gap: 0.25rem; font-size: 0.85rem; font-weight: 500; }
    .checkbox-label { flex-direction: row !important; align-items: center; align-self: end; }
    .action-row { display: flex; gap: 0.5rem; flex-wrap: wrap; }
    .hint { font-size: 0.85rem; color: #475569; margin: 0.5rem 0; }
    .admin-table { width: 100%; border-collapse: collapse; font-size: 0.9rem; }
    .admin-table th, .admin-table td { border-bottom: 1px solid #e2e8f0; padding: 0.5rem; text-align: left; }
    .error-banner { padding: 0.5rem 0.75rem; background: #fee2e2; color: #991b1b; border-radius: 4px; }
    .success-banner { padding: 0.5rem 0.75rem; background: #dcfce7; color: #166534; border-radius: 4px; }
  `],
})
export class SourcesAdminComponent implements OnInit {
  private readonly adminApi = inject(AdminApiService);

  protected readonly sources = signal<AdminSourceDto[]>([]);
  protected readonly loading = signal(false);
  protected readonly saving = signal(false);
  protected readonly savingEgress = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly statusMessage = signal<string | null>(null);

  protected name = '';
  protected kind = 'Document';
  protected rootPath = '';
  protected indexProfile = 'docs';
  protected allowedPrincipalsText = '';
  protected enabled = true;
  protected dataClassification: DataClassification = 'Internal';
  protected allowExternalAiEgress = false;
  protected piiRedactionBeforeExternal = true;

  ngOnInit(): void {
    this.load();
  }

  protected isEgressBlockedByClassification(): boolean {
    return this.dataClassification === 'Confidential' || this.dataClassification === 'Restricted';
  }

  protected onClassificationChange(next: DataClassification): void {
    this.dataClassification = next;
    if (this.isEgressBlockedByClassification()) {
      this.allowExternalAiEgress = false;
    }
  }

  protected load(): void {
    this.loading.set(true);
    this.error.set(null);
    this.adminApi.listSources().subscribe({
      next: (items) => {
        this.sources.set(items);
        this.loading.set(false);
      },
      error: (err) => {
        this.error.set(extractAdminApiError(err, 'Failed to load sources.'));
        this.loading.set(false);
      },
    });
  }

  protected editSource(src: AdminSourceDto): void {
    this.name = src.name;
    this.kind = src.kind;
    this.rootPath = src.rootPath;
    this.indexProfile = src.indexProfile;
    this.allowedPrincipalsText = src.allowedPrincipals.join(', ');
    this.enabled = src.enabled;
    this.dataClassification = src.dataClassification ?? 'Internal';
    this.allowExternalAiEgress = this.isEgressBlockedByClassification() ? false : Boolean(src.allowExternalAiEgress);
    this.piiRedactionBeforeExternal = src.piiRedactionBeforeExternal ?? true;
    this.error.set(null);
    this.statusMessage.set(null);
  }

  protected saveExternalEgress(): void {
    this.error.set(null);
    this.statusMessage.set(null);

    const trimmedName = this.name.trim();
    if (!trimmedName) {
      this.error.set('Source name is required.');
      return;
    }

    const effectiveEgress = this.isEgressBlockedByClassification() ? false : this.allowExternalAiEgress;
    this.allowExternalAiEgress = effectiveEgress;

    this.savingEgress.set(true);
    this.adminApi
      .updateSourceExternalEgress(trimmedName, {
        allowExternalAiEgress: effectiveEgress,
        dataClassification: this.dataClassification,
        piiRedactionBeforeExternal: this.piiRedactionBeforeExternal,
      })
      .subscribe({
        next: (saved) => {
          this.sources.update((list) => {
            const idx = list.findIndex((s) => s.name === saved.name);
            return idx >= 0 ? list.map((s) => (s.name === saved.name ? saved : s)) : [...list, saved];
          });
          this.statusMessage.set(`Updated external egress policy for "${saved.name}".`);
          this.savingEgress.set(false);
        },
        error: (err) => {
          this.error.set(extractAdminApiError(err, 'Failed to update external egress policy.'));
          this.savingEgress.set(false);
        },
      });
  }

  protected saveSource(): void {
    this.error.set(null);
    this.statusMessage.set(null);

    const trimmedName = this.name.trim();
    if (!trimmedName || trimmedName.length > 64 || !/^[a-zA-Z0-9-]+$/.test(trimmedName)) {
      this.error.set('Source name must be 1-64 alphanumeric or hyphen characters.');
      return;
    }
    const principals = this.allowedPrincipalsText
      .split(',')
      .map((p) => p.trim())
      .filter((p) => p.length > 0);
    if (principals.length === 0) {
      this.error.set('At least one allowed principal is required (deny-by-default).');
      return;
    }
    if (!this.indexProfile.trim() || !this.rootPath.trim() || !this.kind.trim()) {
      this.error.set('Kind, root path, and index profile are required.');
      return;
    }

    const effectiveEgress = this.isEgressBlockedByClassification() ? false : this.allowExternalAiEgress;
    this.allowExternalAiEgress = effectiveEgress;

    this.saving.set(true);
    this.adminApi
      .upsertSource(trimmedName, {
        kind: this.kind.trim(),
        rootPath: this.rootPath.trim(),
        indexProfile: this.indexProfile.trim(),
        allowedPrincipals: principals,
        enabled: this.enabled,
        allowExternalAiEgress: effectiveEgress,
        dataClassification: this.dataClassification,
        piiRedactionBeforeExternal: this.piiRedactionBeforeExternal,
      })
      .subscribe({
        next: (saved) => {
          this.sources.update((list) => {
            const idx = list.findIndex((s) => s.name === saved.name);
            return idx >= 0 ? list.map((s) => (s.name === saved.name ? saved : s)) : [...list, saved];
          });
          this.statusMessage.set(`Saved source "${saved.name}".`);
          this.saving.set(false);
        },
        error: (err) => {
          this.error.set(extractAdminApiError(err, 'Failed to save source.'));
          this.saving.set(false);
        },
      });
  }
}
