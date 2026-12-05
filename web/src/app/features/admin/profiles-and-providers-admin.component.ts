import { CommonModule } from '@angular/common';
import { Component, inject, OnInit, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { AdminApiService } from './admin-api.service';
import {
  AdminAiProviderDto,
  AdminIndexProfileDto,
  AiProviderKind,
  extractAdminApiError,
} from './admin.models';

@Component({
  selector: 'app-profiles-and-providers-admin',
  standalone: true,
  imports: [CommonModule, FormsModule],
  template: `
    <section class="admin-section">
      @if (error()) {
        <p class="error-banner" role="alert" data-testid="profiles-providers-error">{{ error() }}</p>
      }
      @if (statusMessage()) {
        <p class="success-banner" role="status" data-testid="profiles-providers-status">{{ statusMessage() }}</p>
      }

      <div class="sub-block">
        <h2>Index Profiles</h2>
        <form class="admin-form" (ngSubmit)="saveProfile()" data-testid="profile-form">
          <div class="form-row">
            <label>
              Profile Name
              <input type="text" [(ngModel)]="profileName" name="profileName" required data-testid="profile-name-input" />
            </label>
            <label>
              Embedding Model
              <input type="text" [(ngModel)]="embeddingModel" name="embeddingModel" required data-testid="profile-model-input" />
            </label>
            <label>
              Dimensions [64..4096]
              <input type="number" [(ngModel)]="embeddingDimensions" name="embeddingDimensions" min="64" max="4096" required data-testid="profile-dims-input" />
            </label>
            <label>
              Full-Text Config
              <input type="text" [(ngModel)]="fullTextConfig" name="fullTextConfig" required data-testid="profile-fts-input" />
            </label>
            <label>
              Target Tokens
              <input type="number" [(ngModel)]="targetTokens" name="targetTokens" min="1" required data-testid="profile-target-input" />
            </label>
            <label>
              Max Tokens
              <input type="number" [(ngModel)]="maxTokens" name="maxTokens" min="1" required data-testid="profile-max-input" />
            </label>
            <label>
              Overlap Tokens
              <input type="number" [(ngModel)]="overlapTokens" name="overlapTokens" min="0" required data-testid="profile-overlap-input" />
            </label>
          </div>
          <button type="submit" [disabled]="savingProfile()" data-testid="profile-save-btn">
            {{ savingProfile() ? 'Saving...' : 'Save Index Profile' }}
          </button>
        </form>

        <table class="admin-table" data-testid="profiles-table">
          <thead>
            <tr>
              <th>Name</th>
              <th>Embedding Model</th>
              <th>Dimensions</th>
              <th>FTS</th>
              <th>Tokens (Target / Max / Overlap)</th>
              <th>Actions</th>
            </tr>
          </thead>
          <tbody>
            @for (p of profiles(); track p.name) {
              <tr>
                <td>{{ p.name }}</td>
                <td>{{ p.embeddingModel }}</td>
                <td>{{ p.embeddingDimensions }}</td>
                <td>{{ p.fullTextConfig }}</td>
                <td>{{ p.targetTokens }} / {{ p.maxTokens }} / {{ p.overlapTokens }}</td>
                <td><button type="button" (click)="editProfile(p)">Edit</button></td>
              </tr>
            }
          </tbody>
        </table>
      </div>

      <div class="sub-block">
        <h2>AI Providers & Models</h2>
        <p class="hint">Secret references point to environment or vault key names only. Raw API keys are never stored or returned.</p>
        <form class="admin-form" (ngSubmit)="saveProvider()" data-testid="provider-form">
          <div class="form-row">
            <label>
              Provider ID
              <input type="text" [(ngModel)]="providerId" name="providerId" required data-testid="provider-id-input" />
            </label>
            <label>
              Role
              <input type="text" [(ngModel)]="providerRole" name="providerRole" required data-testid="provider-role-input" />
            </label>
            <label>
              Provider
              <select [(ngModel)]="providerKind" name="providerKind" data-testid="provider-kind-select">
                <option value="Ollama">Ollama</option>
                <option value="AzureOpenAI">AzureOpenAI</option>
                <option value="OpenAI">OpenAI</option>
                <option value="CopilotSdk">CopilotSdk</option>
              </select>
            </label>
            <label>
              Endpoint URI
              <input type="url" [(ngModel)]="providerEndpoint" name="providerEndpoint" placeholder="https://..." data-testid="provider-endpoint-input" />
            </label>
            <label>
              Model
              <input type="text" [(ngModel)]="providerModel" name="providerModel" required data-testid="provider-model-input" />
            </label>
            <label>
              Deployment Name
              <input type="text" [(ngModel)]="providerDeployment" name="providerDeployment" data-testid="provider-deployment-input" />
            </label>
            <label>
              Secret Ref (env/vault key name, write-only)
              <input
                type="password"
                [(ngModel)]="providerSecretRef"
                name="providerSecretRef"
                autocomplete="off"
                placeholder="e.g. HEMOU_AZURE_OPENAI_KEY"
                data-testid="provider-secretref-input" />
            </label>
            <label class="checkbox-label">
              <input type="checkbox" [(ngModel)]="providerActive" name="providerActive" data-testid="provider-active-input" />
              Active
            </label>
          </div>
          <button type="submit" [disabled]="savingProvider()" data-testid="provider-save-btn">
            {{ savingProvider() ? 'Saving...' : 'Save AI Provider' }}
          </button>
        </form>

        <table class="admin-table" data-testid="providers-table">
          <thead>
            <tr>
              <th>ID</th>
              <th>Role</th>
              <th>Provider</th>
              <th>Endpoint</th>
              <th>Model</th>
              <th>Secret Ref</th>
              <th>Has Secret</th>
              <th>Active</th>
              <th>Actions</th>
            </tr>
          </thead>
          <tbody>
            @for (prov of providers(); track prov.id) {
              <tr>
                <td>{{ prov.id }}</td>
                <td>{{ prov.role }}</td>
                <td>{{ prov.provider }}</td>
                <td>{{ prov.endpoint || '-' }}</td>
                <td>{{ prov.model }}</td>
                <td>{{ prov.secretRef || '-' }}</td>
                <td [attr.data-testid]="'provider-has-secret-' + prov.id">{{ prov.hasSecret ? 'Configured' : 'None' }}</td>
                <td>{{ prov.isActive ? 'Yes' : 'No' }}</td>
                <td><button type="button" (click)="editProvider(prov)">Edit</button></td>
              </tr>
            }
          </tbody>
        </table>
      </div>
    </section>
  `,
  styles: [`
    .admin-section { display: flex; flex-direction: column; gap: 1.5rem; }
    .sub-block { display: flex; flex-direction: column; gap: 0.75rem; }
    .hint { font-size: 0.85rem; color: #475569; margin: 0; }
    .admin-form { border: 1px solid #e2e8f0; border-radius: 6px; padding: 1rem; background: #f8fafc; }
    .form-row { display: grid; grid-template-columns: repeat(auto-fit, minmax(170px, 1fr)); gap: 0.75rem; margin-bottom: 0.75rem; }
    .form-row label { display: flex; flex-direction: column; gap: 0.25rem; font-size: 0.85rem; font-weight: 500; }
    .checkbox-label { flex-direction: row !important; align-items: center; align-self: end; }
    .admin-table { width: 100%; border-collapse: collapse; font-size: 0.9rem; }
    .admin-table th, .admin-table td { border-bottom: 1px solid #e2e8f0; padding: 0.5rem; text-align: left; }
    .error-banner { padding: 0.5rem 0.75rem; background: #fee2e2; color: #991b1b; border-radius: 4px; }
    .success-banner { padding: 0.5rem 0.75rem; background: #dcfce7; color: #166534; border-radius: 4px; }
  `],
})
export class ProfilesAndProvidersAdminComponent implements OnInit {
  private readonly adminApi = inject(AdminApiService);

  protected readonly profiles = signal<AdminIndexProfileDto[]>([]);
  protected readonly providers = signal<AdminAiProviderDto[]>([]);
  protected readonly error = signal<string | null>(null);
  protected readonly statusMessage = signal<string | null>(null);

  protected readonly savingProfile = signal(false);
  protected readonly savingProvider = signal(false);

  // Profile form state
  protected profileName = '';
  protected embeddingModel = 'qwen3-embedding:0.6b';
  protected embeddingDimensions = 1024;
  protected fullTextConfig = 'english';
  protected targetTokens = 400;
  protected maxTokens = 600;
  protected overlapTokens = 50;

  // Provider form state
  protected providerId = '';
  protected providerRole = 'Chat';
  protected providerKind: AiProviderKind = 'Ollama';
  protected providerEndpoint = '';
  protected providerModel = '';
  protected providerDeployment = '';
  protected providerSecretRef = '';
  protected providerActive = true;

  ngOnInit(): void {
    this.loadAll();
  }

  protected loadAll(): void {
    this.adminApi.listIndexProfiles().subscribe({
      next: (items) => this.profiles.set(items),
      error: (err) => this.error.set(extractAdminApiError(err, 'Failed to load index profiles.')),
    });
    this.adminApi.listAiProviders().subscribe({
      next: (items) => this.providers.set(items),
      error: (err) => this.error.set(extractAdminApiError(err, 'Failed to load AI providers.')),
    });
  }

  protected editProfile(p: AdminIndexProfileDto): void {
    this.profileName = p.name;
    this.embeddingModel = p.embeddingModel;
    this.embeddingDimensions = p.embeddingDimensions;
    this.fullTextConfig = p.fullTextConfig;
    this.targetTokens = p.targetTokens;
    this.maxTokens = p.maxTokens;
    this.overlapTokens = p.overlapTokens;
  }

  protected saveProfile(): void {
    this.error.set(null);
    this.statusMessage.set(null);

    const name = this.profileName.trim();
    if (!name || !this.embeddingModel.trim() || !this.fullTextConfig.trim()) {
      this.error.set('Profile name, embedding model, and full-text config are required.');
      return;
    }
    if (this.embeddingDimensions < 64 || this.embeddingDimensions > 4096) {
      this.error.set('Embedding dimensions must be between 64 and 4096.');
      return;
    }
    if (this.targetTokens <= 0 || this.maxTokens < this.targetTokens) {
      this.error.set('Target tokens must be > 0 and max tokens must be >= target tokens.');
      return;
    }
    if (this.overlapTokens < 0 || this.overlapTokens >= this.targetTokens) {
      this.error.set('Overlap tokens must be >= 0 and < target tokens.');
      return;
    }

    this.savingProfile.set(true);
    this.adminApi
      .upsertIndexProfile(name, {
        embeddingModel: this.embeddingModel.trim(),
        embeddingDimensions: Number(this.embeddingDimensions),
        fullTextConfig: this.fullTextConfig.trim(),
        targetTokens: Number(this.targetTokens),
        maxTokens: Number(this.maxTokens),
        overlapTokens: Number(this.overlapTokens),
      })
      .subscribe({
        next: (saved) => {
          this.profiles.update((list) => {
            const idx = list.findIndex((x) => x.name === saved.name);
            return idx >= 0 ? list.map((x) => (x.name === saved.name ? saved : x)) : [...list, saved];
          });
          this.statusMessage.set(`Saved index profile "${saved.name}".`);
          this.savingProfile.set(false);
        },
        error: (err) => {
          this.error.set(extractAdminApiError(err, 'Failed to save index profile.'));
          this.savingProfile.set(false);
        },
      });
  }

  protected editProvider(prov: AdminAiProviderDto): void {
    this.providerId = prov.id;
    this.providerRole = prov.role;
    this.providerKind = prov.provider;
    this.providerEndpoint = prov.endpoint ?? '';
    this.providerModel = prov.model;
    this.providerDeployment = prov.deploymentName ?? '';
    // Secret input is write-only; never prefill from server state.
    this.providerSecretRef = '';
    this.providerActive = prov.isActive;
  }

  protected saveProvider(): void {
    this.error.set(null);
    this.statusMessage.set(null);

    const id = this.providerId.trim();
    if (!id || !this.providerRole.trim() || !this.providerModel.trim()) {
      this.error.set('Provider ID, role, and model are required.');
      return;
    }
    const endpoint = this.providerEndpoint.trim();
    if (endpoint) {
      try {
        const parsed = new URL(endpoint);
        if (!parsed.protocol.startsWith('http')) {
          throw new Error('Invalid protocol');
        }
      } catch {
        this.error.set('Endpoint must be a valid absolute HTTP/HTTPS URI.');
        return;
      }
    }
    const secretRef = this.providerSecretRef.trim();
    if (secretRef && (/^sk-/i.test(secretRef) || /\s/.test(secretRef))) {
      this.error.set('Secret Ref must be an environment or vault key name, not a raw API key.');
      return;
    }

    this.savingProvider.set(true);
    this.adminApi
      .upsertAiProvider(id, {
        role: this.providerRole.trim(),
        provider: this.providerKind,
        endpoint: endpoint || null,
        model: this.providerModel.trim(),
        deploymentName: this.providerDeployment.trim() || null,
        secretRef: secretRef || null,
        isActive: this.providerActive,
      })
      .subscribe({
        next: (saved) => {
          this.providers.update((list) => {
            const idx = list.findIndex((x) => x.id === saved.id);
            return idx >= 0 ? list.map((x) => (x.id === saved.id ? saved : x)) : [...list, saved];
          });
          this.providerSecretRef = '';
          this.statusMessage.set(`Saved AI provider "${saved.id}".`);
          this.savingProvider.set(false);
        },
        error: (err) => {
          this.error.set(extractAdminApiError(err, 'Failed to save AI provider.'));
          this.savingProvider.set(false);
        },
      });
  }
}
