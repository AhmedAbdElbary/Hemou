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
    httpMock.verify();
  });
});
