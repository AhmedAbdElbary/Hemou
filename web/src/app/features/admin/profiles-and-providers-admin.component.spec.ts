import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { describe, expect, it } from 'vitest';
import { ProfilesAndProvidersAdminComponent } from './profiles-and-providers-admin.component';

describe('ProfilesAndProvidersAdminComponent', () => {
  it('shows hasSecret without exposing secret values and rejects raw API keys in secretRef', () => {
    TestBed.configureTestingModule({
      imports: [ProfilesAndProvidersAdminComponent],
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });

    const fixture = TestBed.createComponent(ProfilesAndProvidersAdminComponent);
    fixture.detectChanges();

    const httpMock = TestBed.inject(HttpTestingController);
    httpMock.expectOne((r) => r.url.endsWith('/api/admin/index-profiles')).flush([
      {
        name: 'docs',
        embeddingModel: 'qwen3-embedding:0.6b',
        embeddingDimensions: 1024,
        fullTextConfig: 'english',
        targetTokens: 400,
        maxTokens: 600,
        overlapTokens: 50,
      },
    ]);
    httpMock.expectOne((r) => r.url.endsWith('/api/admin/ai-providers')).flush([
      {
        id: 'default-chat',
        role: 'Chat',
        provider: 'AzureOpenAI',
        endpoint: 'https://my-resource.openai.azure.com',
        model: 'gpt-4o-mini',
        deploymentName: 'gpt-4o-mini',
        secretRef: 'HEMOU_AZURE_OPENAI_KEY',
        hasSecret: true,
        isActive: true,
      },
    ]);
    fixture.detectChanges();

    expect(fixture.nativeElement.querySelector('[data-testid="provider-has-secret-default-chat"]').textContent).toContain(
      'Configured',
    );

    const comp = fixture.componentInstance as unknown as {
      providerId: string;
      providerRole: string;
      providerKind: string;
      providerModel: string;
      providerSecretRef: string;
      saveProvider: () => void;
    };
    comp.providerId = 'default-chat';
    comp.providerRole = 'Chat';
    comp.providerKind = 'OpenAI';
    comp.providerModel = 'gpt-4o-mini';
    comp.providerSecretRef = 'sk-raw-secret-key';
    comp.saveProvider();
    fixture.detectChanges();

    expect(fixture.nativeElement.querySelector('[data-testid="profiles-providers-error"]').textContent).toContain(
      'not a raw API key',
    );

    // Rejects path traversal and Bearer prefixes in secretRef
    comp.providerSecretRef = 'file:../etc/passwd';
    comp.saveProvider();
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('[data-testid="profiles-providers-error"]').textContent).toContain(
      'env:NAME or file:NAME',
    );

    comp.providerSecretRef = 'Bearer tok123';
    comp.saveProvider();
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('[data-testid="profiles-providers-error"]').textContent).toContain(
      'env:NAME or file:NAME',
    );
    httpMock.verify();
  });

  it('renders capability badges, runs testConnection, and warns when embedding provider changes', () => {
    TestBed.configureTestingModule({
      imports: [ProfilesAndProvidersAdminComponent],
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });

    const fixture = TestBed.createComponent(ProfilesAndProvidersAdminComponent);
    fixture.detectChanges();

    const httpMock = TestBed.inject(HttpTestingController);
    httpMock.expectOne((r) => r.url.endsWith('/api/admin/index-profiles')).flush([
      {
        name: 'docs',
        embeddingModel: 'qwen3-embedding:0.6b',
        embeddingDimensions: 1024,
        fullTextConfig: 'english',
        targetTokens: 400,
        maxTokens: 600,
        overlapTokens: 50,
        embeddingProviderId: null,
        extractionProviderId: null,
        ocrProviderId: null,
      },
    ]);
    httpMock.expectOne((r) => r.url.endsWith('/api/admin/ai-providers')).flush([
      {
        id: 'ext-emb',
        role: 'Embedding',
        provider: 'OpenAICompatible',
        endpoint: 'https://api.example.com',
        model: 'text-embedding-3-small',
        secretRef: 'env:EXT_KEY',
        hasSecret: true,
        isActive: true,
        supportsEmbeddings: true,
        supportsExtraction: false,
        supportsOcr: false,
        authScheme: 'bearer',
        isExternal: true,
        embeddingDimensions: 1024,
      },
    ]);
    fixture.detectChanges();

    const badges = fixture.nativeElement.querySelector('[data-testid="provider-badges-ext-emb"]').textContent;
    expect(badges).toContain('Embeddings');
    expect(badges).toContain('External');

    const testBtn: HTMLButtonElement = fixture.nativeElement.querySelector('[data-testid="provider-test-btn-ext-emb"]');
    testBtn.click();
    const testReq = httpMock.expectOne((r) => r.url.endsWith('/api/admin/ai-providers/ext-emb/test-connection'));
    expect(testReq.request.method).toBe('POST');
    testReq.flush({ status: 'ok', latencyMs: 42, model: 'text-embedding-3-small', dimensions: 1024 });
    fixture.detectChanges();

    expect(fixture.nativeElement.querySelector('[data-testid="provider-test-result-ext-emb"]').textContent).toContain('ok (42ms)');

    const comp = fixture.componentInstance as unknown as {
      editProfile: (p: unknown) => void;
      onProfileEmbeddingProviderChange: (id: string) => void;
      profileEmbeddingProviderId: string;
      bindStageProviders: () => void;
    };
    comp.editProfile({
      name: 'docs',
      embeddingModel: 'qwen3-embedding:0.6b',
      embeddingDimensions: 1024,
      fullTextConfig: 'english',
      targetTokens: 400,
      maxTokens: 600,
      overlapTokens: 50,
      embeddingProviderId: null,
    });
    comp.profileEmbeddingProviderId = 'ext-emb';
    comp.onProfileEmbeddingProviderChange('ext-emb');
    fixture.detectChanges();

    expect(fixture.nativeElement.querySelector('[data-testid="profile-embedding-warning"]').textContent).toContain(
      'requires re-index; dimensions must match 1024',
    );

    comp.bindStageProviders();
    const bindReq = httpMock.expectOne((r) => r.url.endsWith('/api/admin/index-profiles/docs/providers'));
    expect(bindReq.request.method).toBe('PUT');
    bindReq.flush({
      name: 'docs',
      embeddingModel: 'qwen3-embedding:0.6b',
      embeddingDimensions: 1024,
      fullTextConfig: 'english',
      targetTokens: 400,
      maxTokens: 600,
      overlapTokens: 50,
      embeddingProviderId: 'ext-emb',
      extractionProviderId: null,
      ocrProviderId: null,
    });
    fixture.detectChanges();
    httpMock.verify();
  });
});
