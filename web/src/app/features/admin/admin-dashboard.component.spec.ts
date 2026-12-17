import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { describe, expect, it } from 'vitest';
import { AdminDashboardComponent } from './admin-dashboard.component';

describe('AdminDashboardComponent', () => {
  it('switches tabs and triggers US-6 reprocess', () => {
    TestBed.configureTestingModule({
      imports: [AdminDashboardComponent],
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])],
    });

    const fixture = TestBed.createComponent(AdminDashboardComponent);
    fixture.detectChanges();

    const httpMock = TestBed.inject(HttpTestingController);
    httpMock.expectOne((r) => r.url.endsWith('/api/admin/sources')).flush([]);

    const reprocessBtn = fixture.nativeElement.querySelector('[data-testid="reprocess-trigger-btn"]') as HTMLButtonElement;
    reprocessBtn.click();

    const repReq = httpMock.expectOne((r) => r.url.endsWith('/api/admin/reprocess') && r.method === 'POST');
    expect(repReq.request.body).toEqual({ source: null, onlyOutdated: true });
    repReq.flush({ queuedJobIds: ['00000000-0000-0000-0000-000000000002'] });

    fixture.detectChanges();
    const status = fixture.nativeElement.querySelector('[data-testid="reprocess-status"]') as HTMLElement;
    expect(status.textContent).toContain('Queued 1 reprocess job(s)');

    const settingsTab = fixture.nativeElement.querySelector('[data-testid="tab-settings"]') as HTMLButtonElement;
    settingsTab.click();
    fixture.detectChanges();

    httpMock.expectOne((r) => r.url.endsWith('/api/admin/settings')).flush({
      ocrEnabled: false,
      ocrLanguages: ['eng'],
      maxUploadBytes: 52428800,
      workerTimeoutSeconds: 60,
      workerMemoryMb: 512,
      retrievalCacheEnabled: true,
      retrievalCacheTtlSeconds: 60,
    });
    httpMock.verify();
  });
});
