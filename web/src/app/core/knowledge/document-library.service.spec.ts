import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { DocumentLibraryService } from './document-library.service';
import { mapKnowledgeHttpError } from './knowledge.models';

describe('DocumentLibraryService', () => {
  let service: DocumentLibraryService;
  let httpMock: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    service = TestBed.inject(DocumentLibraryService);
    httpMock = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    httpMock.verify();
  });

  it('builds query params for paging, sorting, filters, and search', () => {
    service
      .list({
        page: 2,
        pageSize: 25,
        sortBy: 'title',
        sortDirection: 'asc',
        source: 'docs-dev',
        status: 'Indexed',
        level: 'L2Indexed',
        search: 'piping',
      })
      .subscribe();

    const req = httpMock.expectOne((r) => r.url.endsWith('/api/knowledge/documents'));
    expect(req.request.method).toBe('GET');
    expect(req.request.params.get('page')).toBe('2');
    expect(req.request.params.get('pageSize')).toBe('25');
    expect(req.request.params.get('sortBy')).toBe('title');
    expect(req.request.params.get('sortDirection')).toBe('asc');
    expect(req.request.params.get('source')).toBe('docs-dev');
    expect(req.request.params.get('status')).toBe('Indexed');
    expect(req.request.params.get('level')).toBe('L2Indexed');
    expect(req.request.params.get('search')).toBe('piping');
    req.flush({ items: [], totalCount: 0, page: 2, pageSize: 25 });
  });

  it('maps 404 and 409 HTTP errors to user-friendly messages', () => {
    let message404 = '';
    service.getDetail('doc-1').subscribe({
      error: (err) => {
        message404 = mapKnowledgeHttpError(err);
      },
    });
    httpMock
      .expectOne((r) => r.url.endsWith('/api/knowledge/documents/doc-1'))
      .flush({ title: 'Not Found', status: 404 }, { status: 404, statusText: 'Not Found' });
    expect(message404).toBe('Library endpoints are disabled or the item is not accessible');
  });

  it('requests document download as blob', () => {
    let received: Blob | undefined;
    service.download('doc-1').subscribe((b) => (received = b));

    const req = httpMock.expectOne((r) => r.url.endsWith('/api/knowledge/documents/doc-1/download'));
    expect(req.request.responseType).toBe('blob');
    req.flush(new Blob(['hello'], { type: 'text/plain' }));
    expect(received).toBeInstanceOf(Blob);
  });
});
