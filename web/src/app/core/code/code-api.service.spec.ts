import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideHttpClient } from '@angular/common/http';
import { TestBed } from '@angular/core/testing';
import { CodeApiService } from './code-api.service';

describe('CodeApiService', () => {
  let service: CodeApiService;
  let httpMock: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    service = TestBed.inject(CodeApiService);
    httpMock = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    httpMock.verify();
  });

  it('builds snapshot URL by encoding each segment while preserving path slashes', () => {
    const url = service.buildSnapshotUrl('order service', 'abc1234', 'src/Orders/Order Validator#1.cs');
    expect(url).toContain('/api/code/snapshots/order%20service/abc1234/src/Orders/Order%20Validator%231.cs');
  });

  it('requests GET /api/code/repositories', () => {
    service.listRepositories().subscribe((repos) => {
      expect(repos).toHaveLength(1);
      expect(repos[0].name).toBe('order-service');
    });

    const req = httpMock.expectOne((r) => r.url.endsWith('/api/code/repositories'));
    expect(req.request.method).toBe('GET');
    req.flush([
      {
        id: '11111111-1111-1111-1111-111111111111',
        name: 'order-service',
        remoteUrl: 'https://example.invalid/order-service.git',
        branch: 'main',
        lastSyncedCommitSha: 'abcdef123456',
        updatedAtUtc: '2026-12-01T00:00:00Z',
      },
    ]);
  });

  it('requests GET /api/code/symbols with query parameters', () => {
    service
      .searchSymbols({
        q: 'Validate',
        repo: 'order-service',
        language: 'csharp',
        kind: 'method',
        limit: 20,
      })
      .subscribe();

    const req = httpMock.expectOne((r) => r.url.endsWith('/api/code/symbols'));
    expect(req.request.method).toBe('GET');
    expect(req.request.params.get('q')).toBe('Validate');
    expect(req.request.params.get('repo')).toBe('order-service');
    expect(req.request.params.get('language')).toBe('csharp');
    expect(req.request.params.get('kind')).toBe('method');
    expect(req.request.params.get('limit')).toBe('20');
    req.flush([]);
  });

  it('requests GET /api/code/snapshots/{repo}/{commit}/{*path} with per-segment encoding', () => {
    service.getSnapshot('order-service', 'a1b2c3d', 'src/Orders/OrderValidator.cs').subscribe();

    const req = httpMock.expectOne((r) =>
      r.url.endsWith('/api/code/snapshots/order-service/a1b2c3d/src/Orders/OrderValidator.cs'),
    );
    expect(req.request.method).toBe('GET');
    req.flush({
      repositoryName: 'order-service',
      relativePath: 'src/Orders/OrderValidator.cs',
      commitSha: 'a1b2c3d',
      language: 'csharp',
      lineCount: 1,
      content: 'class OrderValidator {}',
      lines: ['class OrderValidator {}'],
    });
  });
});
