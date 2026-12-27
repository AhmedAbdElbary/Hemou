import { CommonModule } from '@angular/common';
import { Component, computed, inject, OnInit, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { AdminApiService } from './admin-api.service';
import {
  AdminAiProviderDto,
  AdminAiProviderTestConnectionResult,
  AdminIndexProfileDto,
  AiAuthScheme,
  AiProviderKind,
  extractAdminApiError,
} from './admin.models';

const SECRET_REF_PATTERN = /^(env|file):[A-Za-z0-9_.\-/]{1,120}$/;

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
        @if (embeddingProviderChanged()) {
          <p class="warning-banner" role="status" data-testid="profile-embedding-warning">
            Changing the embedding provider requires re-index; dimensions must match {{ embeddingDimensions }}.
          </p>
        }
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
            <label>
              Embedding Stage Provider
              <select
                [(ngModel)]="profileEmbeddingProviderId"
                name="profileEmbeddingProviderId"
                (ngModelChange)="onProfileEmbeddingProviderChange($event)"
                data-testid="profile-embedding-provider-select">
                <option value="">(Default Global)</option>
                @for (p of embeddingCapableProviders(); track p.id) {
                  <option [value]="p.id">{{ p.id }} ({{ p.model }}{{ p.embeddingDimensions ? ', ' + p.embeddingDimensions + 'd' : '' }})</option>
                }
              </select>
            </label>
            <label>
              Extraction Stage Provider
              <select
                [(ngModel)]="profileExtractionProviderId"
                name="profileExtractionProviderId"
                data-testid="profile-extraction-provider-select">
                <option value="">(Default Global)</option>
                @for (p of extractionCapableProviders(); track p.id) {
                  <option [value]="p.id">{{ p.id }} ({{ p.model }})</option>
                }
              </select>
            </label>
            <label>
              OCR Stage Provider
              <select
                [(ngModel)]="profileOcrProviderId"
                name="profileOcrProviderId"
                data-testid="profile-ocr-provider-select">
                <option value="">(Default Global)</option>
                @for (p of ocrCapableProviders(); track p.id) {
                  <option [value]="p.id">{{ p.id }} ({{ p.model }})</option>
                }
              </select>
              <small class="hint" data-testid="profile-ocr-pii-hint">
                External OCR is refused for sources with PII pre-redaction enabled (page images cannot be redacted).
              </small>
            </label>
          </div>
          <div class="action-row">
            <button type="submit" [disabled]="savingProfile()" data-testid="profile-save-btn">
              {{ savingProfile() ? 'Saving...' : 'Save Index Profile' }}
            </button>
            <button
              type="button"
              [disabled]="bindingProviders() || !profileName.trim()"
              (click)="bindStageProviders()"
              data-testid="profile-bind-providers-btn">
              {{ bindingProviders() ? 'Binding...' : 'Bind Stage Providers' }}
            </button>
          </div>
        </form>

        <table class="admin-table" data-testid="profiles-table">
          <thead>
            <tr>
              <th>Name</th>
              <th>Embedding Model</th>
              <th>Dimensions</th>
              <th>FTS</th>
              <th>Tokens (Target / Max / Overlap)</th>
              <th>Stage Providers (Emb / Ext / OCR)</th>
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
                <td>{{ p.embeddingProviderId || '-' }} / {{ p.extractionProviderId || '-' }} / {{ p.ocrProviderId || '-' }}</td>
                <td><button type="button" (click)="editProfile(p)">Edit</button></td>
              </tr>
            }
          </tbody>
        </table>
      </div>

      <div class="sub-block">
        <h2>AI Providers &amp; Models</h2>
        <p class="hint">Secret references point to environment or file names only (reference only: env:NAME or file:NAME). Raw API keys are never stored or returned.</p>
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
                <option value="OpenAICompatible">OpenAICompatible</option>
                <option value="ExternalOcrHttp">ExternalOcrHttp</option>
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
              Auth Scheme
              <select [(ngModel)]="providerAuthScheme" name="providerAuthScheme" data-testid="provider-auth-scheme-select">
                <option value="none">none</option>
                <option value="bearer">bearer</option>
                <option value="api-key">api-key</option>
                <option value="custom-header">custom-header</option>
              </select>
            </label>
            @if (providerAuthScheme === 'custom-header') {
              <label>
                Custom Header Name
                <input
                  type="text"
                  [(ngModel)]="providerAuthHeaderName"
                  name="providerAuthHeaderName"
                  placeholder="X-Api-Key"
                  data-testid="provider-auth-header-input" />
              </label>
            }
            <label>
              Secret Ref (reference only: env:NAME or file:NAME)
              <input
                type="password"
                [(ngModel)]="providerSecretRef"
                name="providerSecretRef"
                autocomplete="off"
                placeholder="env:HEMOU_AZURE_OPENAI_KEY"
                data-testid="provider-secretref-input" />
            </label>
            <label>
              Embedding Dims (optional)
              <input type="number" [(ngModel)]="providerEmbeddingDimensions" name="providerEmbeddingDimensions" min="64" max="4096" data-testid="provider-dims-input" />
            </label>
            <label>
              Max Req/Min (optional)
              <input type="number" [(ngModel)]="providerMaxRpm" name="providerMaxRpm" min="1" data-testid="provider-rpm-input" />
            </label>
            <label>
              Max Tokens/Day (optional)
              <input type="number" [(ngModel)]="providerMaxTpd" name="providerMaxTpd" min="1" data-testid="provider-tpd-input" />
            </label>
            <label class="checkbox-label">
              <input type="checkbox" [(ngModel)]="providerSupportsEmbeddings" name="providerSupportsEmbeddings" data-testid="provider-cap-embeddings" />
              Embeddings
            </label>
            <label class="checkbox-label">
              <input type="checkbox" [(ngModel)]="providerSupportsExtraction" name="providerSupportsExtraction" data-testid="provider-cap-extraction" />
              Extraction
            </label>
            <label class="checkbox-label">
              <input type="checkbox" [(ngModel)]="providerSupportsOcr" name="providerSupportsOcr" data-testid="provider-cap-ocr" />
              OCR
            </label>
            <label class="checkbox-label">
              <input type="checkbox" [(ngModel)]="providerIsExternal" name="providerIsExternal" data-testid="provider-external-input" />
              External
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
              <th>Provider</th>
              <th>Model</th>
              <th>Capabilities</th>
              <th>Auth</th>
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
                <td>{{ prov.provider }}</td>
                <td>{{ prov.model }}</td>
                <td>
                  <div class="badge-group" [attr.data-testid]="'provider-badges-' + prov.id">
                    @if (prov.supportsEmbeddings) {
                      <span class="badge">Embeddings</span>
                    }
                    @if (prov.supportsExtraction) {
                      <span class="badge">Extraction</span>
                    }
                    @if (prov.supportsOcr) {
                      <span class="badge">OCR</span>
                    }
                    @if (prov.isExternal) {
                      <span class="badge badge-ext">External</span>
                    }
                  </div>
                </td>
                <td>{{ prov.authScheme || 'bearer' }}</td>
                <td>{{ prov.secretRef || '-' }}</td>
                <td [attr.data-testid]="'provider-has-secret-' + prov.id">{{ prov.hasSecret ? 'Configured' : 'None' }}</td>
                <td>{{ prov.isActive ? 'Yes' : 'No' }}</td>
                <td>
                  <div class="action-row">
                    <button type="button" (click)="editProvider(prov)">Edit</button>
                    <button
                      type="button"
                      [disabled]="testingProviderId() === prov.id"
                      (click)="testConnection(prov.id)"
                      [attr.data-testid]="'provider-test-btn-' + prov.id">
                      {{ testingProviderId() === prov.id ? 'Testing...' : 'Test Connection' }}
                    </button>
                  </div>
                  @if (testResults()[prov.id]; as res) {
                    <div
                      class="test-result"
                      [class.test-ok]="res.status === 'ok'"
                      [class.test-failed]="res.status === 'failed'"
                      [attr.data-testid]="'provider-test-result-' + prov.id">
                      {{ res.status }} ({{ res.latencyMs }}ms)
                      @if (res.dimensions) { · {{ res.dimensions }}d }
                      @if (res.errorCode) { · {{ res.errorCode }} }
                    </div>
                  }
                </td>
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
    .action-row { display: flex; gap: 0.5rem; flex-wrap: wrap; }
    .badge-group { display: flex; gap: 0.25rem; flex-wrap: wrap; }
    .badge { padding: 0.125rem 0.4rem; border-radius: 4px; background: #e2e8f0; color: #1e293b; font-size: 0.75rem; }
    .badge-ext { background: #fef3c7; color: #92400e; }
    .test-result { font-size: 0.78rem; margin-top: 0.25rem; }
    .test-ok { color: #166534; }
    .test-failed { color: #991b1b; }
    .admin-table { width: 100%; border-collapse: collapse; font-size: 0.9rem; }
    .admin-table th, .admin-table td { border-bottom: 1px solid #e2e8f0; padding: 0.5rem; text-align: left; }
    .error-banner { padding: 0.5rem 0.75rem; background: #fee2e2; color: #991b1b; border-radius: 4px; }
    .success-banner { padding: 0.5rem 0.75rem; background: #dcfce7; color: #166534; border-radius: 4px; }
    .warning-banner { padding: 0.5rem 0.75rem; background: #fef3c7; color: #92400e; border-radius: 4px; }
  `],
})
export class ProfilesAndProvidersAdminComponent implements OnInit {
  private readonly adminApi = inject(AdminApiService);

  protected readonly profiles = signal<AdminIndexProfileDto[]>([]);
  protected readonly providers = signal<AdminAiProviderDto[]>([]);
  protected readonly error = signal<string | null>(null);
  protected readonly statusMessage = signal<string | null>(null);

  protected readonly savingProfile = signal(false);
  protected readonly bindingProviders = signal(false);
  protected readonly savingProvider = signal(false);
  protected readonly testingProviderId = signal<string | null>(null);
  protected readonly testResults = signal<Record<string, AdminAiProviderTestConnectionResult>>({});
  protected readonly embeddingProviderChanged = signal(false);

  protected readonly embeddingCapableProviders = computed(() =>
    this.providers().filter((p) => p.isActive && p.supportsEmbeddings),
  );
  protected readonly extractionCapableProviders = computed(() =>
    this.providers().filter((p) => p.isActive && p.supportsExtraction),
  );
  protected readonly ocrCapableProviders = computed(() =>
    this.providers().filter((p) => p.isActive && p.supportsOcr),
  );

  // Profile form state
  protected profileName = '';
  protected embeddingModel = 'qwen3-embedding:0.6b';
  protected embeddingDimensions = 1024;
  protected fullTextConfig = 'english';
  protected targetTokens = 400;
  protected maxTokens = 600;
  protected overlapTokens = 50;
  protected profileEmbeddingProviderId = '';
  protected profileExtractionProviderId = '';
  protected profileOcrProviderId = '';
  private originalEmbeddingProviderId = '';

  // Provider form state
  protected providerId = '';
  protected providerRole = 'Chat';
  protected providerKind: AiProviderKind = 'Ollama';
  protected providerEndpoint = '';
  protected providerModel = '';
  protected providerDeployment = '';
  protected providerAuthScheme: AiAuthScheme = 'bearer';
  protected providerAuthHeaderName = '';
  protected providerSecretRef = '';
  protected providerEmbeddingDimensions: number | null = null;
  protected providerMaxRpm: number | null = null;
  protected providerMaxTpd: number | null = null;
  protected providerSupportsEmbeddings = false;
  protected providerSupportsExtraction = false;
  protected providerSupportsOcr = false;
  protected providerIsExternal = false;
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
    this.profileEmbeddingProviderId = p.embeddingProviderId ?? '';
    this.profileExtractionProviderId = p.extractionProviderId ?? '';
    this.profileOcrProviderId = p.ocrProviderId ?? '';
    this.originalEmbeddingProviderId = this.profileEmbeddingProviderId;
    this.embeddingProviderChanged.set(false);
  }

  protected onProfileEmbeddingProviderChange(nextId: string): void {
    this.embeddingProviderChanged.set(nextId !== this.originalEmbeddingProviderId);
  }

  protected bindStageProviders(): void {
    this.error.set(null);
    this.statusMessage.set(null);

    const name = this.profileName.trim();
    if (!name) {
      this.error.set('Profile name is required.');
      return;
    }

    this.bindingProviders.set(true);
    this.adminApi
      .bindIndexProfileProviders(name, {
        embeddingProviderId: this.profileEmbeddingProviderId || null,
        extractionProviderId: this.profileExtractionProviderId || null,
        ocrProviderId: this.profileOcrProviderId || null,
      })
      .subscribe({
        next: (saved) => {
          this.profiles.update((list) => {
            const idx = list.findIndex((x) => x.name === saved.name);
            return idx >= 0 ? list.map((x) => (x.name === saved.name ? saved : x)) : [...list, saved];
          });
          this.originalEmbeddingProviderId = saved.embeddingProviderId ?? '';
          this.embeddingProviderChanged.set(false);
          this.statusMessage.set(`Bound stage providers for "${saved.name}".`);
          this.bindingProviders.set(false);
        },
        error: (err) => {
          this.error.set(extractAdminApiError(err, 'Failed to bind stage providers.'));
          this.bindingProviders.set(false);
        },
      });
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
        embeddingProviderId: this.profileEmbeddingProviderId || null,
        extractionProviderId: this.profileExtractionProviderId || null,
        ocrProviderId: this.profileOcrProviderId || null,
      })
      .subscribe({
        next: (saved) => {
          this.profiles.update((list) => {
            const idx = list.findIndex((x) => x.name === saved.name);
            return idx >= 0 ? list.map((x) => (x.name === saved.name ? saved : x)) : [...list, saved];
          });
          this.originalEmbeddingProviderId = saved.embeddingProviderId ?? '';
          this.embeddingProviderChanged.set(false);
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
    this.providerAuthScheme = prov.authScheme ?? 'bearer';
    this.providerAuthHeaderName = prov.authHeaderName ?? '';
    // Secret input is write-only; never prefill from server state.
    this.providerSecretRef = '';
    this.providerEmbeddingDimensions = prov.embeddingDimensions ?? null;
    this.providerMaxRpm = prov.maxRequestsPerMinute ?? null;
    this.providerMaxTpd = prov.maxTokensPerDay ?? null;
    this.providerSupportsEmbeddings = Boolean(prov.supportsEmbeddings);
    this.providerSupportsExtraction = Boolean(prov.supportsExtraction);
    this.providerSupportsOcr = Boolean(prov.supportsOcr);
    this.providerIsExternal = Boolean(prov.isExternal);
    this.providerActive = prov.isActive;
  }

  protected testConnection(id: string): void {
    this.error.set(null);
    this.testingProviderId.set(id);
    this.adminApi.testAiProviderConnection(id).subscribe({
      next: (res) => {
        this.testResults.update((cur) => ({ ...cur, [id]: res }));
        this.testingProviderId.set(null);
      },
      error: (err) => {
        this.error.set(extractAdminApiError(err, `Failed to test connection for "${id}".`));
        this.testingProviderId.set(null);
      },
    });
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
    if (secretRef) {
      if (
        /^sk-/i.test(secretRef) ||
        /^Bearer\s+/i.test(secretRef) ||
        secretRef.includes('..') ||
        !SECRET_REF_PATTERN.test(secretRef)
      ) {
        this.error.set('Secret Ref must match env:NAME or file:NAME (reference only, not a raw API key).');
        return;
      }
    }
    if (this.providerAuthScheme === 'custom-header' && !this.providerAuthHeaderName.trim()) {
      this.error.set('Custom Header Name is required when Auth Scheme is custom-header.');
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
        supportsEmbeddings: this.providerSupportsEmbeddings,
        supportsExtraction: this.providerSupportsExtraction,
        supportsOcr: this.providerSupportsOcr,
        authScheme: this.providerAuthScheme,
        authHeaderName: this.providerAuthScheme === 'custom-header' ? this.providerAuthHeaderName.trim() : null,
        isExternal: this.providerIsExternal,
        embeddingDimensions: this.providerEmbeddingDimensions ? Number(this.providerEmbeddingDimensions) : null,
        maxRequestsPerMinute: this.providerMaxRpm ? Number(this.providerMaxRpm) : null,
        maxTokensPerDay: this.providerMaxTpd ? Number(this.providerMaxTpd) : null,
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
