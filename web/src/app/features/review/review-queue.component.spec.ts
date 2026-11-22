import { ComponentFixture, TestBed } from '@angular/core/testing';
import { of } from 'rxjs';
import { vi } from 'vitest';
import { DocumentLibraryService } from '../../core/knowledge/document-library.service';
import { DocumentDetail, PagedResult, ReviewItemDto } from '../../core/knowledge/knowledge.models';
import { ReviewQueueService } from '../../core/knowledge/review-queue.service';
import { ReviewQueueComponent } from './review-queue.component';

describe('ReviewQueueComponent', () => {
  let fixture: ComponentFixture<ReviewQueueComponent>;
  let listSpy: ReturnType<typeof vi.fn>;
  let submitSpy: ReturnType<typeof vi.fn>;
  let getDetailSpy: ReturnType<typeof vi.fn>;

  const sampleReview: ReviewItemDto = {
    id: 'rev-1',
    documentId: 'doc-1',
    documentTitle: 'Drawing 1234',
    fileName: '1234-ME-DWG-001.pdf',
    documentType: 'Drawing',
    fieldName: 'revision',
    reason: 'Unrecognized revision label.',
    status: 'Pending',
    reviewer: null,
    decision: null,
    decisionNote: null,
    correctedValue: null,
    createdAtUtc: '2026-12-01T00:00:00Z',
    resolvedAtUtc: null,
  };

  const sampleDetail: DocumentDetail = {
    id: 'doc-1',
    source: 'docs-dev',
    externalId: '1234.pdf',
    title: 'Drawing 1234',
    fileName: '1234-ME-DWG-001.pdf',
    extension: '.pdf',
    declaredMimeType: 'application/pdf',
    detectedMimeType: 'application/pdf',
    sizeBytes: 1024,
    contentHash: 'a'.repeat(64),
    level: 'L2Indexed',
    status: 'NeedsReview',
    documentType: 'Drawing',
    metadata: { revision: 'BAD-REV' },
    warnings: [],
    parserName: 'PdfPig',
    parserVersion: '1.0.0',
    classificationConfidence: 0.95,
    classificationMethod: 'ConfigRule',
    classifierVersion: '1.0.0',
    extractorVersion: '1.0.0',
    revisionGroupId: null,
    revisionLabel: 'BAD-REV',
    isCurrentRevision: false,
    embeddingModel: 'qwen3-embedding:0.6b',
    indexProfile: 'docs',
    isOutdated: false,
    errorMessage: null,
    createdAtUtc: '2026-12-01T00:00:00Z',
    updatedAtUtc: '2026-12-01T00:00:00Z',
    version: 1,
    extractedFields: [
      {
        id: 'f-1',
        fieldName: 'revision',
        value: 'BAD-REV',
        normalizedValue: 'BAD-REV',
        confidence: 0.45,
        method: 'ZoneTemplate',
        page: 1,
        pageWidthPdfUnits: 1190,
        pageHeightPdfUnits: 842,
        bbox: { left: 0.9, bottom: 0.04, right: 0.97, top: 0.09, pageWidthPdfUnits: 1190, pageHeightPdfUnits: 842 },
        isPersonalData: false,
        isHumanCorrected: false,
        correctedBy: null,
        correctedAtUtc: null,
        version: 1,
        extractorVersion: '1.0.0',
      },
    ],
    revisionHistory: [],
  };

  beforeEach(async () => {
    const page: PagedResult<ReviewItemDto> = {
      items: [sampleReview],
      totalCount: 1,
      page: 1,
      pageSize: 50,
    };

    listSpy = vi.fn().mockReturnValue(of(page));
    submitSpy = vi.fn().mockReturnValue(of({ ...sampleReview, status: 'Corrected', decision: 'Correct', correctedValue: 'B' }));
    getDetailSpy = vi.fn().mockReturnValue(of(sampleDetail));

    await TestBed.configureTestingModule({
      imports: [ReviewQueueComponent],
      providers: [
        { provide: ReviewQueueService, useValue: { list: listSpy, submitDecision: submitSpy } },
        {
          provide: DocumentLibraryService,
          useValue: {
            getDetail: getDetailSpy,
            getInlinePdfUrl: (id: string) => `/api/knowledge/documents/${id}/download?inline=true`,
          },
        },
      ],
    }).compileComponents();

    fixture = TestBed.createComponent(ReviewQueueComponent);
    fixture.detectChanges();
  });

  it('loads pending review items and renders bbox overlay for selected field', () => {
    const el = fixture.nativeElement as HTMLElement;
    expect(listSpy).toHaveBeenCalled();
    expect(el.textContent).toContain('1234-ME-DWG-001.pdf');
    expect(el.querySelector('.bbox-overlay')).not.toBeNull();
  });

  it('submits Correct decision with updated field value', () => {
    const el = fixture.nativeElement as HTMLElement;
    const inputs = el.querySelectorAll('.form-grid input');
    const correctedInput = inputs[1] as HTMLInputElement;
    correctedInput.value = 'B';
    correctedInput.dispatchEvent(new Event('input'));
    fixture.detectChanges();

    const correctBtn = el.querySelector('.btn-correct') as HTMLButtonElement;
    correctBtn.click();
    fixture.detectChanges();

    expect(submitSpy).toHaveBeenCalledWith('rev-1', expect.objectContaining({
      decision: 'Correct',
      correctedValue: 'B',
      fieldName: 'revision',
    }));
  });
});
