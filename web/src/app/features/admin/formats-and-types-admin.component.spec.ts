import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { describe, expect, it } from 'vitest';
import { FormatsAndTypesAdminComponent } from './formats-and-types-admin.component';

describe('FormatsAndTypesAdminComponent', () => {
  it('validates format/doc-type/template rules and saves valid format', () => {
    TestBed.configureTestingModule({
      imports: [FormatsAndTypesAdminComponent],
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });

    const fixture = TestBed.createComponent(FormatsAndTypesAdminComponent);
    fixture.detectChanges();

    const httpMock = TestBed.inject(HttpTestingController);
    httpMock.expectOne((r) => r.url.endsWith('/api/admin/formats')).flush([]);
    httpMock.expectOne((r) => r.url.endsWith('/api/admin/document-types')).flush([]);
    httpMock.expectOne((r) => r.url.endsWith('/api/admin/templates')).flush([]);

    const comp = fixture.componentInstance as unknown as {
      formatName: string;
      formatExtensionsText: string;
      formatMimeTypesText: string;
      formatParserName: string;
      formatEnabled: boolean;
      saveFormat: () => void;
      docTypeName: string;
      fieldName: string;
      saveDocumentType: () => void;
    };

    // Rejects forbidden metadata field name
    comp.docTypeName = 'Drawing';
    comp.fieldName = 'allowed_principals';
    comp.saveDocumentType();
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('[data-testid="formats-types-error"]').textContent).toContain('forbidden');

    // Saves valid format
    comp.formatName = 'dxf';
    comp.formatExtensionsText = '.dxf';
    comp.formatMimeTypesText = 'application/dxf';
    comp.formatParserName = 'PlainText';
    comp.formatEnabled = true;
    comp.saveFormat();

    const putReq = httpMock.expectOne((r) => r.url.endsWith('/api/admin/formats/dxf') && r.method === 'PUT');
    putReq.flush({
      name: 'dxf',
      extensions: ['.dxf'],
      mimeTypes: ['application/dxf'],
      enabled: true,
      maxBytes: 20971520,
      parserName: 'PlainText',
    });
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('[data-testid="formats-table"]').textContent).toContain('.dxf');
    httpMock.verify();
  });
});
