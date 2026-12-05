import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { describe, expect, it } from 'vitest';
import { JobsAdminComponent } from './jobs-admin.component';

describe('JobsAdminComponent', () => {
  it('loads jobs and retries DeadLettered job', () => {
    TestBed.configureTestingModule({
      imports: [JobsAdminComponent],
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });

    const fixture = TestBed.createComponent(JobsAdminComponent);
    fixture.detectChanges();

    const httpMock = TestBed.inject(HttpTestingController);
    const listReq = httpMock.expectOne((r) => r.url.endsWith('/api/admin/jobs'));
    listReq.flush({
      items: [
        {
          id: '00000000-0000-0000-0000-000000000001',
          source: 'docs-dev',
          kind: 'FullSync',
          status: 'DeadLettered',
          retryCount: 3,
          discovered: 10,
          processed: 9,
          failed: 1,
          errorMessage: 'Worker timed out.',
          requestedAtUtc: '2026-12-01T12:00:00Z',
          completedAtUtc: '2026-12-01T12:05:00Z',
        },
      ],
      totalCount: 1,
    });
    fixture.detectChanges();

    const retryBtn = fixture.nativeElement.querySelector(
      '[data-testid="job-retry-00000000-0000-0000-0000-000000000001"]',
    ) as HTMLButtonElement;
    retryBtn.click();

    const retryReq = httpMock.expectOne((r) =>
      r.url.endsWith('/api/admin/jobs/00000000-0000-0000-0000-000000000001/retry'),
    );
    retryReq.flush({
      id: '00000000-0000-0000-0000-000000000001',
      source: 'docs-dev',
      kind: 'FullSync',
      status: 'Queued',
      retryCount: 3,
      discovered: 10,
      processed: 9,
      failed: 1,
      errorMessage: null,
      requestedAtUtc: '2026-12-01T12:00:00Z',
      completedAtUtc: null,
    });
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('[data-testid="jobs-status"]').textContent).toContain('Queued');
    httpMock.verify();
  });
});
