import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import { environment } from '../../../environments/environment';
import { DataSubjectRequestResponse } from './data-subject-requests.models';
import { DataSubjectRequestsService } from './data-subject-requests.service';

describe('DataSubjectRequestsService', () => {
  let service: DataSubjectRequestsService;
  let httpMock: HttpTestingController;
  const baseUrl = `${environment.apiBaseUrl}/api/privacy/data-subject-requests`;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    service = TestBed.inject(DataSubjectRequestsService);
    httpMock = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    httpMock.verify();
  });

  it('creates a data subject request via POST /api/privacy/data-subject-requests', () => {
    let result: DataSubjectRequestResponse | undefined;
    service
      .create({ type: 'Export', subjectId: null, reason: 'GDPR access' })
      .subscribe((res) => (result = res));

    const req = httpMock.expectOne(baseUrl);
    expect(req.request.method).toBe('POST');
    expect(req.request.body).toEqual({
      type: 'Export',
      subjectId: null,
      reason: 'GDPR access',
    });

    const mockResponse: DataSubjectRequestResponse = {
      id: 'dsr-1',
      type: 'Export',
      subjectId: 'user-1',
      status: 'Pending',
      requestedBy: 'user-1',
      requestedAtUtc: '2026-12-02T04:00:00Z',
      completedAtUtc: null,
      failureReason: null,
      completedSteps: [],
    };
    req.flush(mockResponse, { status: 202, statusText: 'Accepted' });

    expect(result).toEqual(mockResponse);
  });

  it('lists requests with and without subjectId query parameter', () => {
    let listAll: DataSubjectRequestResponse[] | undefined;
    service.list().subscribe((res) => (listAll = res));

    const reqAll = httpMock.expectOne(baseUrl);
    expect(reqAll.request.method).toBe('GET');
    expect(reqAll.request.params.has('subjectId')).toBe(false);
    reqAll.flush([]);
    expect(listAll).toEqual([]);

    let listSubject: DataSubjectRequestResponse[] | undefined;
    service.list('user-42').subscribe((res) => (listSubject = res));

    const reqSubject = httpMock.expectOne(
      (r) =>
        r.url === baseUrl &&
        r.params.get('subjectId') === 'user-42',
    );
    expect(reqSubject.request.method).toBe('GET');
    reqSubject.flush([]);
    expect(listSubject).toEqual([]);
  });

  it('gets a single request by id and downloads export as blob', () => {
    let detail: DataSubjectRequestResponse | undefined;
    service.getById('dsr/1').subscribe((res) => (detail = res));

    const detailReq = httpMock.expectOne(`${baseUrl}/dsr%2F1`);
    expect(detailReq.request.method).toBe('GET');
    detailReq.flush({
      id: 'dsr/1',
      type: 'Export',
      subjectId: 'user-1',
      status: 'Completed',
      requestedBy: 'user-1',
      requestedAtUtc: '2026-12-02T04:00:00Z',
      completedAtUtc: '2026-12-02T04:01:00Z',
      failureReason: null,
      completedSteps: ['ConversationsExported'],
    });
    expect(detail?.status).toBe('Completed');

    let blobResult: Blob | undefined;
    service.downloadExport('dsr-9').subscribe((b) => (blobResult = b));

    const exportReq = httpMock.expectOne(`${baseUrl}/dsr-9/export`);
    expect(exportReq.request.method).toBe('GET');
    expect(exportReq.request.responseType).toBe('blob');
    exportReq.flush(new Blob(['{"ok":true}'], { type: 'application/json' }));
    expect(blobResult).toBeInstanceOf(Blob);
  });
});
