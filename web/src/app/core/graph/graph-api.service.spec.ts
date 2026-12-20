import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { GraphApiService } from './graph-api.service';

describe('GraphApiService', () => {
  let service: GraphApiService;
  let httpMock: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    service = TestBed.inject(GraphApiService);
    httpMock = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    httpMock.verify();
  });

  it('calls the graph endpoints with the expected parameters', () => {
    service.getLimits().subscribe();
    httpMock.expectOne((r) => r.url.endsWith('/api/graph/limits')).flush({ maxDepth: 3, maxNodes: 1, maxEdges: 1 });

    service.searchNodes('OrderPlaced', 20).subscribe();
    const search = httpMock.expectOne((r) => r.url.endsWith('/api/graph/nodes'));
    expect(search.request.params.get('q')).toBe('OrderPlaced');
    expect(search.request.params.get('limit')).toBe('20');
    search.flush([]);

    service.getImpact('node 1', 'downstream', 2).subscribe();
    const impact = httpMock.expectOne((r) => r.url.endsWith('/api/graph/nodes/node%201/impact'));
    expect(impact.request.params.get('direction')).toBe('downstream');
    expect(impact.request.params.get('depth')).toBe('2');
    impact.flush({});

    service.getEdgeEvidence('e-1').subscribe();
    httpMock.expectOne((r) => r.url.endsWith('/api/graph/edges/e-1/evidence')).flush({});
  });
});
