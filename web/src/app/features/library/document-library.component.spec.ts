import { ComponentFixture, TestBed } from '@angular/core/testing';
import { of, throwError } from 'rxjs';
import { vi } from 'vitest';
import { DocumentLibraryService } from '../../core/knowledge/document-library.service';
import { DocumentDetail, DocumentSummary, PagedResult } from '../../core/knowledge/knowledge.models';
import { DocumentLibraryComponent } from './document-library.component';

describe('DocumentLibraryComponent', () => {
  let fixture: ComponentFixture<DocumentLibraryComponent>;
  let listSpy: ReturnType<typeof vi.fn>;
  let detailSpy: ReturnType<typeof vi.fn>;
  let downloadSpy: ReturnType<typeof vi.fn>;

  const sampleDoc: DocumentSummary = {
    id: 'doc-1',
    source: 'docs-dev',
    externalId: 'piping.md',
    title: 'Piping Spec',
    fileName: 'piping.md',
    extension: '.md',
    detectedMimeType: 'text/markdown',
    sizeBytes: 2048,
    level: 'L2Indexed',
    status: 'Indexed',
    documentType: 'Generic',
    isOutdated: false,
    createdAtUtc: '2026-12-01T00:00:00Z',
    updatedAtUtc: '2026-12-01T01:00:00Z',
  };

  const sampleDetail: DocumentDetail = {
    ...sampleDoc,
    declaredMimeType: 'text/markdown',
    contentHash: 'a'.repeat(64),
    metadata: {},
    warnings: ['Minor warning'],
    parserName: 'Markdig',
    parserVersion: '1.0.0',
    classificationConfidence: 0.95,
    classificationMethod: 'ConfigRule',
    classifierVersion: '1.0.0',
    extractorVersion: null,
    revisionGroupId: null,
    revisionLabel: null,
    isCurrentRevision: true,
    embeddingModel: 'qwen3-embedding:0.6b',
    indexProfile: 'docs',
    errorMessage: null,
    version: 1,
    extractedFields: [],
    revisionHistory: [],
  };

  beforeEach(async () => {
    listSpy = vi.fn(() =>
      of<PagedResult<DocumentSummary>>({
        items: [sampleDoc],
        totalCount: 30,
        page: 1,
        pageSize: 20,
      }),
    );
    detailSpy = vi.fn(() => of(sampleDetail));
    downloadSpy = vi.fn(() => of(new Blob(['content'], { type: 'text/markdown' })));

    await TestBed.configureTestingModule({
      imports: [DocumentLibraryComponent],
      providers: [
        {
          provide: DocumentLibraryService,
          useValue: { list: listSpy, getDetail: detailSpy, download: downloadSpy },
        },
      ],
    }).compileComponents();

    fixture = TestBed.createComponent(DocumentLibraryComponent);
    fixture.detectChanges();
  });

  it('renders documents and reloads on filter, sort, and pagination', () => {
    const rows = fixture.nativeElement.querySelectorAll('tbody tr');
    expect(rows.length).toBe(1);
    expect(rows[0].textContent).toContain('Piping Spec');

    const statusSelect = fixture.nativeElement.querySelector('select.status-select') as HTMLSelectElement;
    statusSelect.value = 'Indexed';
    statusSelect.dispatchEvent(new Event('change'));
    fixture.detectChanges();
    expect(listSpy).toHaveBeenLastCalledWith(expect.objectContaining({ status: 'Indexed', page: 1 }));

    const titleSortBtn = fixture.nativeElement.querySelector('th button.sort-btn') as HTMLButtonElement;
    titleSortBtn.click();
    fixture.detectChanges();
    expect(listSpy).toHaveBeenLastCalledWith(expect.objectContaining({ sortBy: 'title', sortDirection: 'asc' }));

    const nextPageBtn = fixture.nativeElement.querySelector('button.next-page') as HTMLButtonElement;
    nextPageBtn.click();
    fixture.detectChanges();
    expect(listSpy).toHaveBeenLastCalledWith(expect.objectContaining({ page: 2 }));
  });

  it('loads detail panel on row click and triggers download', () => {
    const origCreateObjectUrl = URL.createObjectURL;
    const origRevokeObjectUrl = URL.revokeObjectURL;
    URL.createObjectURL = vi.fn(() => 'blob:mock');
    URL.revokeObjectURL = vi.fn();

    try {
      const row = fixture.nativeElement.querySelector('tbody tr') as HTMLTableRowElement;
      row.click();
      fixture.detectChanges();
      expect(detailSpy).toHaveBeenCalledWith('doc-1');
      expect(fixture.nativeElement.querySelector('.detail-panel')?.textContent).toContain('Minor warning');

      const dlBtn = fixture.nativeElement.querySelector('tbody tr button.download-btn') as HTMLButtonElement;
      dlBtn.click();
      expect(downloadSpy).toHaveBeenCalledWith('doc-1');
    } finally {
      URL.createObjectURL = origCreateObjectUrl;
      URL.revokeObjectURL = origRevokeObjectUrl;
    }
  });

  it('loads the document once from the keyboard-focusable title button', () => {
    (fixture.nativeElement.querySelector('tbody button.title-btn') as HTMLButtonElement).click();
    fixture.detectChanges();

    expect(detailSpy).toHaveBeenCalledTimes(1);
    expect(fixture.nativeElement.querySelector('tbody button.title-btn').getAttribute('aria-current')).toBe('true');
  });

  it('surfaces error message when list fails', () => {
    listSpy.mockReturnValueOnce(throwError(() => new Error('boom')));
    const refreshBtn = fixture.nativeElement.querySelector('button.refresh-btn') as HTMLButtonElement;
    refreshBtn.click();
    fixture.detectChanges();

    expect(fixture.nativeElement.querySelector('.alert.error')?.textContent).toContain('An unexpected error occurred.');
  });
});
