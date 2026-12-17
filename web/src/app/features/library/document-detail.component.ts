import { DatePipe, DecimalPipe } from '@angular/common';
import { Component, DestroyRef, effect, inject, input, output, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { DocumentLibraryService } from '../../core/knowledge/document-library.service';
import {
  DocumentChunkDto,
  DocumentDetail,
  mapKnowledgeHttpError,
} from '../../core/knowledge/knowledge.models';
import { SourcePreviewDrawerComponent } from '../preview/source-preview-drawer/source-preview-drawer.component';

@Component({
  selector: 'app-document-detail',
  imports: [DatePipe, DecimalPipe, SourcePreviewDrawerComponent],
  templateUrl: './document-detail.component.html',
  styleUrl: './document-detail.component.css',
})
export class DocumentDetailComponent {
  private readonly library = inject(DocumentLibraryService);
  private readonly destroyRef = inject(DestroyRef);

  readonly detail = input.required<DocumentDetail>();
  readonly selectRevision = output<string>();
  readonly downloadRequested = output<DocumentDetail>();

  protected readonly activeTab = signal<'overview' | 'chunks'>('overview');
  protected readonly previewOpen = signal(false);
  protected readonly chunks = signal<DocumentChunkDto[]>([]);
  protected readonly chunksLoading = signal(false);
  protected readonly chunksError = signal<string | null>(null);
  private loadedChunksForId: string | null = null;

  constructor() {
    effect(() => {
      const currentId = this.detail().id;
      if (this.loadedChunksForId !== currentId) {
        this.chunks.set([]);
        this.chunksError.set(null);
        this.loadedChunksForId = null;
        if (this.activeTab() === 'chunks') {
          this.loadChunks(currentId);
        }
      }
    });
  }

  protected setTab(tab: 'overview' | 'chunks'): void {
    this.activeTab.set(tab);
    if (tab === 'chunks') {
      const id = this.detail().id;
      if (this.loadedChunksForId !== id) {
        this.loadChunks(id);
      }
    }
  }

  protected confidenceClass(confidence: number): string {
    if (confidence >= 0.85) {
      return 'conf-high';
    }
    if (confidence >= 0.7) {
      return 'conf-med';
    }
    return 'conf-low';
  }

  private loadChunks(documentId: string): void {
    this.chunksLoading.set(true);
    this.chunksError.set(null);

    this.library
      .getChunks(documentId)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (items) => {
          this.chunks.set(items);
          this.loadedChunksForId = documentId;
          this.chunksLoading.set(false);
        },
        error: (err) => {
          this.chunksError.set(mapKnowledgeHttpError(err));
          this.chunksLoading.set(false);
        },
      });
  }
}
