import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { describe, expect, it } from 'vitest';
import { SourcesAdminComponent } from './sources-admin.component';

describe('SourcesAdminComponent', () => {
  it('loads sources, validates client-side rules, and displays server 400 errors', () => {
    TestBed.configureTestingModule({
      imports: [SourcesAdminComponent],
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });

    const fixture = TestBed.createComponent(SourcesAdminComponent);
    fixture.detectChanges();

    const httpMock = TestBed.inject(HttpTestingController);
    httpMock.expectOne((r) => r.url.endsWith('/api/admin/sources')).flush([
      {
        name: 'docs-dev',
        kind: 'Document',
        rootPath: './samples/docs',
        indexProfile: 'docs',
        allowedPrincipals: ['group:engineering'],
        enabled: true,
        updatedAtUtc: '2026-12-01T12:00:00Z',
      },
    ]);
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('[data-testid="sources-table"]').textContent).toContain('docs-dev');

    // Client-side validation rejects empty principals
    const comp = fixture.componentInstance as unknown as {
      name: string;
      rootPath: string;
      allowedPrincipalsText: string;
      saveSource: () => void;
    };
    comp.name = 'new-src';
    comp.rootPath = './samples/new';
    comp.allowedPrincipalsText = '';
    comp.saveSource();
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('[data-testid="sources-error"]').textContent).toContain('allowed principal');

    // Valid client payload -> server 400 surfaces ValidationProblemDetails
    comp.allowedPrincipalsText = 'group:eng';
    comp.saveSource();
    const putReq = httpMock.expectOne((r) => r.url.endsWith('/api/admin/sources/new-src'));
    putReq.flush(
      { title: 'Validation failed', errors: { indexProfile: ['Unknown index profile.'] } },
      { status: 400, statusText: 'Bad Request' },
    );
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('[data-testid="sources-error"]').textContent).toContain('Unknown index profile.');
    httpMock.verify();
  });

  it('disables and forces off external egress for Confidential/Restricted sources and saves egress policy', async () => {
    TestBed.configureTestingModule({
      imports: [SourcesAdminComponent],
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });

    const fixture = TestBed.createComponent(SourcesAdminComponent);
    fixture.detectChanges();

    const httpMock = TestBed.inject(HttpTestingController);
    httpMock.expectOne((r) => r.url.endsWith('/api/admin/sources')).flush([
      {
        name: 'docs-dev',
        kind: 'Document',
        rootPath: './samples/docs',
        indexProfile: 'docs',
        allowedPrincipals: ['group:engineering'],
        enabled: true,
        updatedAtUtc: '2026-12-01T12:00:00Z',
        allowExternalAiEgress: true,
        dataClassification: 'Internal',
        piiRedactionBeforeExternal: true,
      },
    ]);
    fixture.detectChanges();
    await fixture.whenStable();

    const comp = fixture.componentInstance as unknown as {
      name: string;
      allowExternalAiEgress: boolean;
      saveExternalEgress: () => void;
    };
    const nameInput: HTMLInputElement = fixture.nativeElement.querySelector('[data-testid="source-name-input"]');
    nameInput.value = 'docs-dev';
    nameInput.dispatchEvent(new Event('input'));

    const classSelect: HTMLSelectElement = fixture.nativeElement.querySelector('[data-testid="source-classification-select"]');
    comp.allowExternalAiEgress = true;
    classSelect.value = 'Confidential';
    classSelect.dispatchEvent(new Event('change'));
    await fixture.whenStable();
    fixture.detectChanges();

    const egressToggle: HTMLInputElement = fixture.nativeElement.querySelector('[data-testid="source-egress-toggle"]');
    expect(egressToggle.disabled).toBe(true);
    expect(comp.allowExternalAiEgress).toBe(false);

    classSelect.value = 'Public';
    classSelect.dispatchEvent(new Event('change'));
    await fixture.whenStable();
    fixture.detectChanges();
    expect(egressToggle.disabled).toBe(false);
    comp.allowExternalAiEgress = true;
    comp.saveExternalEgress();

    const egressReq = httpMock.expectOne((r) => r.url.endsWith('/api/admin/sources/docs-dev/external-egress'));
    expect(egressReq.request.method).toBe('PUT');
    expect(egressReq.request.body).toEqual({
      allowExternalAiEgress: true,
      dataClassification: 'Public',
      piiRedactionBeforeExternal: true,
    });
    egressReq.flush({
      name: 'docs-dev',
      kind: 'Document',
      rootPath: './samples/docs',
      indexProfile: 'docs',
      allowedPrincipals: ['group:engineering'],
      enabled: true,
      updatedAtUtc: '2026-12-01T12:00:00Z',
      allowExternalAiEgress: true,
      dataClassification: 'Public',
      piiRedactionBeforeExternal: true,
    });
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('[data-testid="source-pii-ocr-banner"]').textContent).toContain('disables external OCR');
    const piiToggle: HTMLInputElement = fixture.nativeElement.querySelector('[data-testid="source-pii-redaction-input"]');
    piiToggle.click();
    await fixture.whenStable();
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('[data-testid="source-pii-ocr-banner"]')).toBeNull();
    httpMock.verify();
  });
});
