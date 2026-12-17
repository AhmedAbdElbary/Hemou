import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import { AdminApiService } from './admin-api.service';

describe('AdminApiService', () => {
  let service: AdminApiService;
  let httpMock: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    service = TestBed.inject(AdminApiService);
    httpMock = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    httpMock.verify();
  });

  it('calls sources GET and PUT endpoints', () => {
    service.listSources().subscribe();
    const listReq = httpMock.expectOne((r) => r.url.endsWith('/api/admin/sources') && r.method === 'GET');
    listReq.flush([]);

    service
      .upsertSource('docs-dev', {
        kind: 'Document',
        rootPath: './samples/docs',
        indexProfile: 'docs',
        allowedPrincipals: ['group:engineering'],
        enabled: true,
      })
      .subscribe();
    const putReq = httpMock.expectOne((r) => r.url.endsWith('/api/admin/sources/docs-dev') && r.method === 'PUT');
    expect(putReq.request.body.allowedPrincipals).toEqual(['group:engineering']);
    putReq.flush({});
  });

  it('calls jobs list with filters and retry POST', () => {
    service.listJobs({ status: 'DeadLettered', source: 'docs-dev', limit: 25, offset: 0 }).subscribe();
    const listReq = httpMock.expectOne(
      (r) =>
        r.url.endsWith('/api/admin/jobs') &&
        r.params.get('status') === 'DeadLettered' &&
        r.params.get('source') === 'docs-dev' &&
        r.params.get('limit') === '25',
    );
    listReq.flush({ items: [], totalCount: 0 });

    service.retryJob('job-123').subscribe();
    const retryReq = httpMock.expectOne((r) => r.url.endsWith('/api/admin/jobs/job-123/retry') && r.method === 'POST');
    retryReq.flush({});
  });

  it('calls formats, document-types, templates, index-profiles, ai-providers, settings, and reprocess', () => {
    service.listFormats().subscribe();
    httpMock.expectOne((r) => r.url.endsWith('/api/admin/formats')).flush([]);

    service
      .upsertFormat('dxf', {
        extensions: ['.dxf'],
        mimeTypes: ['application/dxf'],
        enabled: true,
        maxBytes: 1024,
        parserName: 'PlainText',
      })
      .subscribe();
    httpMock.expectOne((r) => r.url.endsWith('/api/admin/formats/dxf') && r.method === 'PUT').flush({});

    service.listDocumentTypes().subscribe();
    httpMock.expectOne((r) => r.url.endsWith('/api/admin/document-types')).flush([]);

    service.upsertDocumentType('Drawing', { description: 'CAD', classifierRules: [], fields: [] }).subscribe();
    httpMock.expectOne((r) => r.url.endsWith('/api/admin/document-types/Drawing') && r.method === 'PUT').flush({});

    service.listTemplates().subscribe();
    httpMock.expectOne((r) => r.url.endsWith('/api/admin/templates')).flush([]);

    service.upsertTemplate('iso-a3', { documentType: 'Drawing', signatureRules: ['ISO'], zones: [] }).subscribe();
    httpMock.expectOne((r) => r.url.endsWith('/api/admin/templates/iso-a3') && r.method === 'PUT').flush({});

    service.listIndexProfiles().subscribe();
    httpMock.expectOne((r) => r.url.endsWith('/api/admin/index-profiles')).flush([]);

    service
      .upsertIndexProfile('docs', {
        embeddingModel: 'qwen3-embedding:0.6b',
        embeddingDimensions: 1024,
        fullTextConfig: 'english',
        targetTokens: 400,
        maxTokens: 600,
        overlapTokens: 50,
      })
      .subscribe();
    httpMock.expectOne((r) => r.url.endsWith('/api/admin/index-profiles/docs') && r.method === 'PUT').flush({});

    service.listAiProviders().subscribe();
    httpMock.expectOne((r) => r.url.endsWith('/api/admin/ai-providers')).flush([]);

    service
      .upsertAiProvider('default-chat', {
        role: 'Chat',
        provider: 'Ollama',
        endpoint: 'http://127.0.0.1:11434',
        model: 'llama3.2:3b',
        isActive: true,
      })
      .subscribe();
    httpMock.expectOne((r) => r.url.endsWith('/api/admin/ai-providers/default-chat') && r.method === 'PUT').flush({});

    service.getSettings().subscribe();
    httpMock.expectOne((r) => r.url.endsWith('/api/admin/settings') && r.method === 'GET').flush({});

    service
      .updateSettings({
        ocrEnabled: false,
        ocrLanguages: ['eng'],
        maxUploadBytes: 52428800,
        workerTimeoutSeconds: 60,
        workerMemoryMb: 512,
        retrievalCacheEnabled: true,
        retrievalCacheTtlSeconds: 60,
      })
      .subscribe();
    httpMock.expectOne((r) => r.url.endsWith('/api/admin/settings') && r.method === 'PUT').flush({});

    service.reprocess({ source: null, onlyOutdated: true }).subscribe();
    const repReq = httpMock.expectOne((r) => r.url.endsWith('/api/admin/reprocess') && r.method === 'POST');
    expect(repReq.request.body).toEqual({ source: null, onlyOutdated: true });
    repReq.flush({ queuedJobIds: ['job-1'] });
  });
});
