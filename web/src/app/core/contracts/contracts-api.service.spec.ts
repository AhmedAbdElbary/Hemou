import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideHttpClient } from '@angular/common/http';
import { TestBed } from '@angular/core/testing';
import { ContractsApiService } from './contracts-api.service';

describe('ContractsApiService', () => {
  let service: ContractsApiService;
  let httpMock: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    service = TestBed.inject(ContractsApiService);
    httpMock = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    httpMock.verify();
  });

  it('requests GET /api/contracts with paging and filter parameters', () => {
    service
      .listContracts({ page: 2, pageSize: 20, kind: 'OpenApi', repositoryId: 'repo-1', path: 'contracts/' })
      .subscribe((page) => expect(page.totalCount).toBe(0));

    const req = httpMock.expectOne((r) => r.url.endsWith('/api/contracts'));
    expect(req.request.method).toBe('GET');
    expect(req.request.params.get('page')).toBe('2');
    expect(req.request.params.get('pageSize')).toBe('20');
    expect(req.request.params.get('kind')).toBe('OpenApi');
    expect(req.request.params.get('repositoryId')).toBe('repo-1');
    expect(req.request.params.get('path')).toBe('contracts/');
    req.flush({ items: [], totalCount: 0, page: 2, pageSize: 20 });
  });

  it('omits empty filters', () => {
    service.listContracts({ kind: '', path: '' }).subscribe();

    const req = httpMock.expectOne((r) => r.url.endsWith('/api/contracts'));
    expect(req.request.params.keys()).toEqual([]);
    req.flush({ items: [], totalCount: 0, page: 1, pageSize: 20 });
  });

  it('requests GET /api/contracts/{id} with an encoded id', () => {
    service.getContract('a/b').subscribe();

    const req = httpMock.expectOne((r) => r.url.endsWith('/api/contracts/a%2Fb'));
    expect(req.request.method).toBe('GET');
    req.flush({});
  });
});
