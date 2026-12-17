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

  it('preserves existing field normalizerKey, validatorKey, and regex whitespace on description edits', () => {
    TestBed.configureTestingModule({
      imports: [FormatsAndTypesAdminComponent],
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });

    const fixture = TestBed.createComponent(FormatsAndTypesAdminComponent);
    fixture.detectChanges();

    const httpMock = TestBed.inject(HttpTestingController);
    httpMock.expectOne((r) => r.url.endsWith('/api/admin/formats')).flush([]);
    httpMock.expectOne((r) => r.url.endsWith('/api/admin/document-types')).flush([
      {
        name: 'CustomSpec',
        description: 'Initial description',
        classifierRules: [{ pattern: 'SPEC', weight: 1.0 }],
        fields: [
          {
            name: 'tag_code',
            dataType: 'String',
            required: true,
            validationRegex: '^ABC$|DEF ',
            isPersonalData: false,
            normalizerKey: 'trim_upper',
            validatorKey: 'non_empty',
          },
        ],
      },
    ]);
    httpMock.expectOne((r) => r.url.endsWith('/api/admin/templates')).flush([]);

    const comp = fixture.componentInstance as unknown as {
      editDocumentType: (dt: {
        name: string;
        description: string;
        classifierRules: Array<{ pattern: string; weight: number }>;
        fields: Array<{
          name: string;
          dataType: string;
          required: boolean;
          validationRegex: string | null;
          isPersonalData: boolean;
          normalizerKey: string | null;
          validatorKey: string | null;
        }>;
      }) => void;
      docTypeDescription: string;
      saveDocumentType: () => void;
    };

    comp.editDocumentType({
      name: 'CustomSpec',
      description: 'Initial description',
      classifierRules: [{ pattern: 'SPEC', weight: 1.0 }],
      fields: [
        {
          name: 'tag_code',
          dataType: 'String',
          required: true,
          validationRegex: '^ABC$|DEF ',
          isPersonalData: false,
          normalizerKey: 'trim_upper',
          validatorKey: 'non_empty',
        },
      ],
    });
    comp.docTypeDescription = 'Updated description';
    comp.saveDocumentType();

    const putReq = httpMock.expectOne(
      (r) => r.url.endsWith('/api/admin/document-types/CustomSpec') && r.method === 'PUT',
    );
    expect(putReq.request.body.fields[0]).toEqual({
      name: 'tag_code',
      dataType: 'String',
      required: true,
      validationRegex: '^ABC$|DEF ',
      isPersonalData: false,
      normalizerKey: 'trim_upper',
      validatorKey: 'non_empty',
    });
    putReq.flush({ name: 'CustomSpec', ...putReq.request.body });

    // Whitespace-only regex (" ") must also be preserved verbatim rather than coerced to null.
    comp.editDocumentType({
      name: 'SpaceSpec',
      description: 'Space constraint',
      classifierRules: [],
      fields: [
        {
          name: 'spaced_field',
          dataType: 'String',
          required: false,
          validationRegex: ' ',
          isPersonalData: false,
          normalizerKey: null,
          validatorKey: null,
        },
      ],
    });
    comp.saveDocumentType();

    const spaceReq = httpMock.expectOne(
      (r) => r.url.endsWith('/api/admin/document-types/SpaceSpec') && r.method === 'PUT',
    );
    expect(spaceReq.request.body.fields[0].validationRegex).toBe(' ');
    spaceReq.flush({ name: 'SpaceSpec', ...spaceReq.request.body });
    httpMock.verify();
  });
});
