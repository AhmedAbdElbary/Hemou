import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { IngestionJobsService } from './ingestion-jobs.service';
import { mapKnowledgeHttpError } from './knowledge.models';

describe('IngestionJobsService', () => {
  let service: IngestionJobsService;
  let httpMock: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    service = TestBed.inject(IngestionJobsService);
    httpMock = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    httpMock.verify();
  });

  it('posts start job and maps 409 conflict to user-friendly message', () => {
    let message409 = '';
    service.start({ source: 'docs-dev' }).subscribe({
      error: (err) => {
        message409 = mapKnowledgeHttpError(err);
      },
    });

    const req = httpMock.expectOne((r) => r.url.endsWith('/api/ingestion/jobs'));
    expect(req.request.method).toBe('POST');
    expect(req.request.body).toEqual({ source: 'docs-dev' });
    req.flush(
      { title: 'Conflict', status: 409, detail: 'An active job already exists.' },
      { status: 409, statusText: 'Conflict' },
    );

    expect(message409).toBe('An ingestion job is already running for this source');
  });

  it('posts reprocess request with source and onlyOutdated', () => {
    let jobIds: string[] = [];
    service.reprocess({ source: 'docs-dev', onlyOutdated: true }).subscribe((r) => (jobIds = r.jobIds));

    const req = httpMock.expectOne((r) => r.url.endsWith('/api/knowledge/documents/reprocess'));
    expect(req.request.method).toBe('POST');
    expect(req.request.body).toEqual({ source: 'docs-dev', onlyOutdated: true });
    req.flush({ jobIds: ['job-1'] });
    expect(jobIds).toEqual(['job-1']);
  });
});
