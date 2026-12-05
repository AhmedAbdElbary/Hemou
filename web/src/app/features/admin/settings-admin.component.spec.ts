import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { describe, expect, it } from 'vitest';
import { SettingsAdminComponent } from './settings-admin.component';

describe('SettingsAdminComponent', () => {
  it('loads and updates system settings', () => {
    TestBed.configureTestingModule({
      imports: [SettingsAdminComponent],
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });

    const fixture = TestBed.createComponent(SettingsAdminComponent);
    fixture.detectChanges();

    const httpMock = TestBed.inject(HttpTestingController);
    httpMock.expectOne((r) => r.url.endsWith('/api/admin/settings') && r.method === 'GET').flush({
      ocrEnabled: false,
      ocrLanguages: ['eng'],
      maxUploadBytes: 52428800,
      workerTimeoutSeconds: 60,
      workerMemoryMb: 512,
      retrievalCacheEnabled: true,
      retrievalCacheTtlSeconds: 60,
    });
    fixture.detectChanges();

    const saveBtn = fixture.nativeElement.querySelector('[data-testid="settings-save-btn"]') as HTMLButtonElement;
    saveBtn.click();

    const putReq = httpMock.expectOne((r) => r.url.endsWith('/api/admin/settings') && r.method === 'PUT');
    putReq.flush({
      ocrEnabled: false,
      ocrLanguages: ['eng'],
      maxUploadBytes: 52428800,
      workerTimeoutSeconds: 60,
      workerMemoryMb: 512,
      retrievalCacheEnabled: true,
      retrievalCacheTtlSeconds: 60,
    });
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('[data-testid="settings-status"]').textContent).toContain('Settings updated');
    httpMock.verify();
  });
});
