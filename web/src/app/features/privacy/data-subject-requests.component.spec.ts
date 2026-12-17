import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { environment } from '../../../environments/environment';
import { AuthService } from '../../core/auth/auth.service';
import { DataSubjectRequestsComponent } from './data-subject-requests.component';
import { DataSubjectRequestResponse } from './data-subject-requests.models';

describe('DataSubjectRequestsComponent', () => {
  let httpMock: HttpTestingController;
  let auth: AuthService;
  const baseUrl = `${environment.apiBaseUrl}/api/privacy/data-subject-requests`;

  const sampleExportCompleted: DataSubjectRequestResponse = {
    id: 'dsr-exp-1',
    type: 'Export',
    subjectId: 'eng-1',
    status: 'Completed',
    requestedBy: 'eng-1',
    requestedAtUtc: '2026-12-02T04:00:00Z',
    completedAtUtc: '2026-12-02T04:01:00Z',
    failureReason: null,
    completedSteps: ['ConversationsExported', 'FeedbackExported'],
  };

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [DataSubjectRequestsComponent],
      providers: [provideHttpClient(), provideHttpClientTesting()],
    }).compileComponents();

    httpMock = TestBed.inject(HttpTestingController);
    auth = TestBed.inject(AuthService);
    auth.setTestSession('eng-1', ['Engineer']);
  });

  afterEach(() => {
    httpMock.verify();
    vi.restoreAllMocks();
  });

  it('submits a self data export request and hides admin section for non-admin', () => {
    const fixture = TestBed.createComponent(DataSubjectRequestsComponent);
    fixture.detectChanges();

    const listReq = httpMock.expectOne(baseUrl);
    listReq.flush([]);
    fixture.detectChanges();

    expect(fixture.nativeElement.querySelector('[data-testid="dsr-admin-section"]')).toBeNull();

    const reasonInput = fixture.nativeElement.querySelector(
      '[data-testid="dsr-self-reason"]',
    ) as HTMLInputElement;
    reasonInput.value = 'Annual check';
    reasonInput.dispatchEvent(new Event('input'));
    fixture.detectChanges();

    const exportBtn = fixture.nativeElement.querySelector(
      '[data-testid="dsr-export-btn"]',
    ) as HTMLButtonElement;
    exportBtn.click();

    const postReq = httpMock.expectOne(baseUrl);
    expect(postReq.request.method).toBe('POST');
    expect(postReq.request.body).toEqual({
      type: 'Export',
      subjectId: null,
      reason: 'Annual check',
    });
    postReq.flush(sampleExportCompleted, { status: 202, statusText: 'Accepted' });
    fixture.detectChanges();

    expect(fixture.nativeElement.querySelector('[data-testid="dsr-status"]').textContent).toContain(
      'Export request submitted (Completed).',
    );
    expect(
      fixture.nativeElement.querySelector('[data-testid="dsr-row-dsr-exp-1"]'),
    ).not.toBeNull();
  });

  it('requires explicit DELETE confirmation before submitting self data deletion', () => {
    const fixture = TestBed.createComponent(DataSubjectRequestsComponent);
    fixture.detectChanges();
    httpMock.expectOne(baseUrl).flush([]);
    fixture.detectChanges();

    const deleteBtn = fixture.nativeElement.querySelector(
      '[data-testid="dsr-delete-btn"]',
    ) as HTMLButtonElement;
    deleteBtn.click();
    fixture.detectChanges();

    const confirmBox = fixture.nativeElement.querySelector(
      '[data-testid="dsr-delete-confirm"]',
    ) as HTMLElement;
    expect(confirmBox).not.toBeNull();
    expect(confirmBox.textContent).toContain('Original documents');
    expect(confirmBox.textContent).toContain('audit hash-chain');
    expect(confirmBox.textContent).toContain('Pseudonymized');

    const confirmSubmit = fixture.nativeElement.querySelector(
      '[data-testid="dsr-delete-confirm-submit"]',
    ) as HTMLButtonElement;
    expect(confirmSubmit.disabled).toBe(true);
    httpMock.expectNone((r) => r.method === 'POST');

    const confirmInput = fixture.nativeElement.querySelector(
      '[data-testid="dsr-delete-confirm-input"]',
    ) as HTMLInputElement;
    confirmInput.value = 'DELETE';
    confirmInput.dispatchEvent(new Event('input'));
    fixture.detectChanges();

    expect(confirmSubmit.disabled).toBe(false);
    confirmSubmit.click();

    const postReq = httpMock.expectOne(baseUrl);
    expect(postReq.request.method).toBe('POST');
    expect(postReq.request.body).toEqual({
      type: 'Delete',
      subjectId: null,
      reason: null,
    });
    postReq.flush(
      {
        id: 'dsr-del-1',
        type: 'Delete',
        subjectId: 'eng-1',
        status: 'InProgress',
        requestedBy: 'eng-1',
        requestedAtUtc: '2026-12-02T04:05:00Z',
        completedAtUtc: null,
        failureReason: null,
        completedSteps: ['ConversationsDeleted'],
      },
      { status: 202, statusText: 'Accepted' },
    );
    fixture.detectChanges();

    expect(fixture.nativeElement.querySelector('[data-testid="dsr-delete-confirm"]')).toBeNull();
    expect(
      fixture.nativeElement.querySelector('[data-testid="dsr-inprogress-hint"]'),
    ).not.toBeNull();
  });

  it('displays clear error messages for 403, 409, and 410 responses', () => {
    const fixture = TestBed.createComponent(DataSubjectRequestsComponent);
    fixture.detectChanges();
    httpMock.expectOne(baseUrl).flush([sampleExportCompleted]);
    fixture.detectChanges();

    // 409 on export download
    const downloadBtn = fixture.nativeElement.querySelector(
      '[data-testid="dsr-download-dsr-exp-1"]',
    ) as HTMLButtonElement;
    downloadBtn.click();
    const req409 = httpMock.expectOne(`${baseUrl}/dsr-exp-1/export`);
    req409.flush(new Blob(['{"message":"Not completed"}'], { type: 'application/json' }), {
      status: 409,
      statusText: 'Conflict',
    });
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('[data-testid="dsr-error"]').textContent).toContain(
      '409',
    );

    // 410 on export download
    downloadBtn.click();
    const req410 = httpMock.expectOne(`${baseUrl}/dsr-exp-1/export`);
    req410.flush(new Blob(['{"message":"Expired"}'], { type: 'application/json' }), {
      status: 410,
      statusText: 'Gone',
    });
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('[data-testid="dsr-error"]').textContent).toContain(
      '410',
    );

    // 404 on export download
    downloadBtn.click();
    const req404 = httpMock.expectOne(`${baseUrl}/dsr-exp-1/export`);
    req404.flush(new Blob(['{"message":"Not found"}'], { type: 'application/json' }), {
      status: 404,
      statusText: 'Not Found',
    });
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('[data-testid="dsr-error"]').textContent).toContain(
      '404',
    );

    // 403 on POST
    const exportBtn = fixture.nativeElement.querySelector(
      '[data-testid="dsr-export-btn"]',
    ) as HTMLButtonElement;
    exportBtn.click();
    const req403 = httpMock.expectOne(baseUrl);
    req403.flush({ message: 'Forbidden' }, { status: 403, statusText: 'Forbidden' });
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('[data-testid="dsr-error"]').textContent).toContain(
      '403',
    );
  });

  it('shows admin section for Admin role and allows acting on behalf of a subject', () => {
    auth.setTestSession('admin-1', ['Admin']);
    const fixture = TestBed.createComponent(DataSubjectRequestsComponent);
    fixture.detectChanges();
    httpMock.expectOne(baseUrl).flush([]);
    fixture.detectChanges();

    const adminSection = fixture.nativeElement.querySelector(
      '[data-testid="dsr-admin-section"]',
    ) as HTMLElement;
    expect(adminSection).not.toBeNull();
    expect(
      fixture.nativeElement.querySelector('[data-testid="dsr-admin-audit-note"]').textContent,
    ).toContain('audit log');

    const subjectInput = fixture.nativeElement.querySelector(
      '[data-testid="dsr-admin-subject-input"]',
    ) as HTMLInputElement;
    subjectInput.value = 'user-99';
    subjectInput.dispatchEvent(new Event('input'));

    const adminReason = fixture.nativeElement.querySelector(
      '[data-testid="dsr-admin-reason"]',
    ) as HTMLInputElement;
    adminReason.value = 'Ticket SEC-42';
    adminReason.dispatchEvent(new Event('input'));
    fixture.detectChanges();

    const adminLoadBtn = fixture.nativeElement.querySelector(
      '[data-testid="dsr-admin-load-btn"]',
    ) as HTMLButtonElement;
    adminLoadBtn.click();

    const subjectListReq = httpMock.expectOne(
      (r) =>
        r.url === baseUrl &&
        r.params.get('subjectId') === 'user-99',
    );
    subjectListReq.flush([]);

    const adminExportBtn = fixture.nativeElement.querySelector(
      '[data-testid="dsr-admin-export-btn"]',
    ) as HTMLButtonElement;
    adminExportBtn.click();

    const postReq = httpMock.expectOne(baseUrl);
    expect(postReq.request.body).toEqual({
      type: 'Export',
      subjectId: 'user-99',
      reason: 'Ticket SEC-42',
    });
    postReq.flush(
      {
        ...sampleExportCompleted,
        id: 'dsr-exp-99',
        subjectId: 'user-99',
        requestedBy: 'admin-1',
      },
      { status: 202, statusText: 'Accepted' },
    );
    fixture.detectChanges();

    expect(
      fixture.nativeElement.querySelector('[data-testid="dsr-row-dsr-exp-99"]'),
    ).not.toBeNull();
  });
});
