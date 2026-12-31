import { DatePipe } from '@angular/common';
import { Component, DestroyRef, OnInit, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { AuthService } from '../../core/auth/auth.service';
import { DocumentLibraryService } from '../../core/knowledge/document-library.service';
import {
  DocumentDetail,
  DocumentSummary,
  mapKnowledgeHttpError,
} from '../../core/knowledge/knowledge.models';
import { DocumentDetailComponent } from './document-detail.component';
import { DocumentUploadComponent } from './document-upload/document-upload.component';

@Component({
  selector: 'app-document-library',
  imports: [DatePipe, DocumentDetailComponent, DocumentUploadComponent],
  templateUrl: './document-library.component.html',
  styleUrl: './document-library.component.css',
})
export class DocumentLibraryComponent implements OnInit {
  private readonly library = inject(DocumentLibraryService);
  private readonly auth = inject(AuthService);
  private readonly destroyRef = inject(DestroyRef);
  private searchTimer: ReturnType<typeof setTimeout> | null = null;

  protected readonly canUpload = computed(() =>
    this.auth.hasAnyRole(['DocumentController', 'Admin']),
  );

  protected readonly documents = signal<DocumentSummary[]>([]);
  protected readonly totalCount = signal(0);
  protected readonly page = signal(1);
  protected readonly pageSize = signal(20);
  protected readonly sortBy = signal<string>('updatedAt');
  protected readonly sortDirection = signal<'asc' | 'desc'>('desc');
  protected readonly sourceFilter = signal('');
  protected readonly statusFilter = signal('');
  protected readonly levelFilter = signal('');
  protected readonly searchFilter = signal('');
  protected readonly documentTypeFilter = signal('');
  protected readonly revisionFilter = signal<'current' | 'superseded' | 'all'>('current');
  protected readonly metadataKeyFilter = signal('');
  protected readonly metadataValueFilter = signal('');
  protected readonly filtersOpen = signal(false);
  protected readonly activeFilterCount = computed(() => [
    this.sourceFilter().trim(), this.statusFilter(), this.levelFilter(), this.documentTypeFilter(),
    this.revisionFilter() !== 'current', this.metadataKeyFilter().trim(), this.metadataValueFilter().trim(),
  ].filter(Boolean).length);

  protected readonly isLoading = signal(false);
  protected readonly errorMessage = signal<string | null>(null);
  protected readonly selectedDetail = signal<DocumentDetail | null>(null);
  protected readonly detailLoading = signal(false);
  protected readonly totalPages = computed(() => Math.max(1, Math.ceil(this.totalCount() / this.pageSize())));

  protected readonly statuses = ['Pending', 'Indexed', 'NeedsReview', 'Unsupported', 'NeedsOcr', 'Failed'];
  protected readonly levels = ['L0Stored', 'L1Parsed', 'L2Indexed'];
  protected readonly documentTypes = ['Drawing', 'TechnicalSpecification', 'Certificate', 'Generic'];

  constructor() {
    this.destroyRef.onDestroy(() => {
      if (this.searchTimer !== null) {
        clearTimeout(this.searchTimer);
      }
    });
  }

  ngOnInit(): void {
    this.loadDocuments();
  }

  protected loadDocuments(): void {
    this.isLoading.set(true);
    this.errorMessage.set(null);

    this.library
      .list({
        page: this.page(),
        pageSize: this.pageSize(),
        sortBy: this.sortBy(),
        sortDirection: this.sortDirection(),
        source: this.sourceFilter().trim() || undefined,
        status: this.statusFilter() || undefined,
        level: this.levelFilter() || undefined,
        search: this.searchFilter().trim() || undefined,
        documentType: this.documentTypeFilter() || undefined,
        revision: this.revisionFilter(),
        metadataKey: this.metadataKeyFilter().trim() || undefined,
        metadataValue: this.metadataValueFilter().trim() || undefined,
      })
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (res) => {
          this.documents.set(res.items);
          this.totalCount.set(res.totalCount);
          this.isLoading.set(false);
        },
        error: (err) => {
          this.errorMessage.set(mapKnowledgeHttpError(err));
          this.isLoading.set(false);
        },
      });
  }

  protected onSourceChange(event: Event): void {
    this.sourceFilter.set((event.target as HTMLInputElement).value);
    this.page.set(1);
    this.loadDocuments();
  }

  protected onStatusChange(event: Event): void {
    this.statusFilter.set((event.target as HTMLSelectElement).value);
    this.page.set(1);
    this.loadDocuments();
  }

  protected onLevelChange(event: Event): void {
    this.levelFilter.set((event.target as HTMLSelectElement).value);
    this.page.set(1);
    this.loadDocuments();
  }

  protected onDocumentTypeChange(event: Event): void {
    this.documentTypeFilter.set((event.target as HTMLSelectElement).value);
    this.page.set(1);
    this.loadDocuments();
  }

  protected onRevisionFilterChange(event: Event): void {
    this.revisionFilter.set((event.target as HTMLSelectElement).value as 'current' | 'superseded' | 'all');
    this.page.set(1);
    this.loadDocuments();
  }

  protected onMetadataKeyChange(event: Event): void {
    this.metadataKeyFilter.set((event.target as HTMLInputElement).value);
    this.page.set(1);
    this.loadDocuments();
  }

  protected onMetadataValueChange(event: Event): void {
    this.metadataValueFilter.set((event.target as HTMLInputElement).value);
    this.page.set(1);
    this.loadDocuments();
  }

  protected selectDocumentById(id: string): void {
    this.detailLoading.set(true);
    this.library
      .getDetail(id)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (detail) => {
          this.selectedDetail.set(detail);
          this.detailLoading.set(false);
        },
        error: (err) => {
          this.errorMessage.set(mapKnowledgeHttpError(err));
          this.detailLoading.set(false);
        },
      });
  }

  protected onSearchInput(event: Event): void {
    const value = (event.target as HTMLInputElement).value;
    this.searchFilter.set(value);
    if (this.searchTimer !== null) {
      clearTimeout(this.searchTimer);
    }
    this.searchTimer = setTimeout(() => {
      this.page.set(1);
      this.loadDocuments();
    }, 300);
  }

  protected toggleSort(column: string): void {
    if (this.sortBy() === column) {
      this.sortDirection.set(this.sortDirection() === 'asc' ? 'desc' : 'asc');
    } else {
      this.sortBy.set(column);
      this.sortDirection.set('asc');
    }
    this.page.set(1);
    this.loadDocuments();
  }

  protected goToPage(nextPage: number): void {
    if (nextPage < 1 || nextPage > this.totalPages()) {
      return;
    }
    this.page.set(nextPage);
    this.loadDocuments();
  }

  protected selectDocument(doc: DocumentSummary): void {
    this.detailLoading.set(true);
    this.library
      .getDetail(doc.id)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (detail) => {
          this.selectedDetail.set(detail);
          this.detailLoading.set(false);
        },
        error: (err) => {
          this.errorMessage.set(mapKnowledgeHttpError(err));
          this.detailLoading.set(false);
        },
      });
  }

  protected downloadDocument(doc: { id: string; fileName: string }, event?: Event): void {
    event?.stopPropagation();
    this.library
      .download(doc.id)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (blob) => {
          const url = URL.createObjectURL(blob);
          const anchor = document.createElement('a');
          anchor.href = url;
          anchor.download = doc.fileName;
          anchor.click();
          URL.revokeObjectURL(url);
        },
        error: (err) => {
          this.errorMessage.set(mapKnowledgeHttpError(err));
        },
      });
  }

  protected ariaSort(column: string): 'ascending' | 'descending' | null {
    if (this.sortBy() !== column) {
      return null;
    }
    return this.sortDirection() === 'asc' ? 'ascending' : 'descending';
  }

  protected formatBytes(bytes: number): string {
    if (bytes < 1024) {
      return `${bytes} B`;
    }
    if (bytes < 1024 * 1024) {
      return `${(bytes / 1024).toFixed(1)} KB`;
    }
    return `${(bytes / (1024 * 1024)).toFixed(1)} MB`;
  }
}
