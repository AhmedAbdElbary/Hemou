import { ComponentFixture, TestBed } from '@angular/core/testing';
import { of } from 'rxjs';
import { vi } from 'vitest';
import { DocumentLibraryService } from '../../core/knowledge/document-library.service';
import { DocumentChunkDto, DocumentDetail } from '../../core/knowledge/knowledge.models';
import { DocumentDetailComponent } from './document-detail.component';

describe('DocumentDetailComponent', () => {
  let fixture: ComponentFixture<DocumentDetailComponent>;
  let getChunksSpy: ReturnType<typeof vi.fn>;

  const sampleDetail: DocumentDetail = {
    id: 'doc-1',
    source: 'docs-dev',
    externalId: 'dwg.pdf',
    title: 'Pump Skid P-101 General Arrangement',
    fileName: '1234-ME-DWG-001-rev-B.pdf',
    extension: '.pdf',
    declaredMimeType: 'application/pdf',
    detectedMimeType: 'application/pdf',
    sizeBytes: 4096,
    contentHash: 'a'.repeat(64),
    level: 'L2Indexed',
    status: 'Indexed',
    documentType: 'Drawing',
    metadata: { drawing_number: '1234-ME-DWG-001', revision: 'B' },
    warnings: [],
    parserName: 'PdfPig',
    parserVersion: '1.0.0',
    classificationConfidence: 0.95,
    classificationMethod: 'ConfigRule',
    classifierVersion: '1.0.0',
    extractorVersion: '1.0.0',
    revisionGroupId: 'grp-1',
    revisionLabel: 'B',
    isCurrentRevision: true,
    embeddingModel: 'qwen3-embedding:0.6b',
    indexProfile: 'docs',
    isOutdated: false,
    errorMessage: null,
    createdAtUtc: '2026-12-01T00:00:00Z',
    updatedAtUtc: '2026-12-01T01:00:00Z',
    version: 2,
    extractedFields: [
      {
        id: 'f-1',
        fieldName: 'drawing_number',
        value: '1234-ME-DWG-001',
        normalizedValue: '1234-ME-DWG-001',
        confidence: 0.96,
        method: 'ZoneTemplate',
        page: 1,
        pageWidthPdfUnits: 1190,
        pageHeightPdfUnits: 842,
        bbox: { left: 0.72, bottom: 0.04, right: 0.9, top: 0.09, pageWidthPdfUnits: 1190, pageHeightPdfUnits: 842 },
        isPersonalData: false,
        isHumanCorrected: false,
        correctedBy: null,
        correctedAtUtc: null,
        version: 1,
        extractorVersion: '1.0.0',
      },
      {
        id: 'f-2',
        fieldName: 'drawn_by',
        value: 'J. Smith',
        normalizedValue: 'J. Smith',
        confidence: 0.96,
        method: 'ZoneTemplate',
        page: 1,
        pageWidthPdfUnits: 1190,
        pageHeightPdfUnits: 842,
        bbox: null,
        isPersonalData: true,
        isHumanCorrected: false,
        correctedBy: null,
        correctedAtUtc: null,
        version: 1,
        extractorVersion: '1.0.0',
      },
    ],
    revisionHistory: [
      {
        documentId: 'doc-1',
        title: 'Rev B',
        fileName: '1234-ME-DWG-001-rev-B.pdf',
        revisionLabel: 'B',
        status: 'Indexed',
        isCurrentRevision: true,
        createdAtUtc: '2026-12-01T01:00:00Z',
      },
    ],
  };

  beforeEach(async () => {
    const chunk: DocumentChunkDto = {
      id: 'c-1',
      ordinal: 0,
      content: 'Drawing 1234-ME-DWG-001 Rev B',
      locatorJson: '{"pageNumber":1,"sectionPath":"title-block"}',
      documentType: 'Drawing',
      isCurrentRevision: true,
      tokenCount: 12,
      createdAtUtc: '2026-12-01T01:00:00Z',
    };
    getChunksSpy = vi.fn().mockReturnValue(of([chunk]));

    await TestBed.configureTestingModule({
      imports: [DocumentDetailComponent],
      providers: [
        {
          provide: DocumentLibraryService,
          useValue: { getChunks: getChunksSpy },
        },
      ],
    }).compileComponents();

    fixture = TestBed.createComponent(DocumentDetailComponent);
    fixture.componentRef.setInput('detail', sampleDetail);
    fixture.detectChanges();
  });

  it('renders extracted fields with confidence badges and PII tags', () => {
    const el = fixture.nativeElement as HTMLElement;
    expect(el.textContent).toContain('1234-ME-DWG-001');
    expect(el.textContent).toContain('96%');
    expect(el.textContent).toContain('PII');
    expect(el.textContent).toContain('Rev B');
  });

  it('loads admin chunks when Chunks tab is clicked', () => {
    const el = fixture.nativeElement as HTMLElement;
    const chunksTab = Array.from(el.querySelectorAll('button[role="tab"]')).find((b) =>
      b.textContent?.includes('Chunks'),
    ) as HTMLButtonElement;
    chunksTab.click();
    fixture.detectChanges();

    expect(getChunksSpy).toHaveBeenCalledWith('doc-1');
    expect(el.textContent).toContain('Drawing 1234-ME-DWG-001 Rev B');
  });
});
