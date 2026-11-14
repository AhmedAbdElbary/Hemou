import { DatePipe, DecimalPipe } from '@angular/common';
import { Component, DestroyRef, OnInit, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { DocumentLibraryService } from '../../core/knowledge/document-library.service';
import {
  DocumentDetail,
  ExtractedFieldDto,
  ReviewDecisionAction,
  ReviewItemDto,
  mapKnowledgeHttpError,
} from '../../core/knowledge/knowledge.models';
import { ReviewQueueService } from '../../core/knowledge/review-queue.service';
import { PdfRegionViewerComponent } from '../../shared/pdf-region-viewer/pdf-region-viewer.component';

@Component({
  selector: 'app-review-queue',
  imports: [DatePipe, DecimalPipe, PdfRegionViewerComponent],
  templateUrl: './review-queue.component.html',
  styleUrl: './review-queue.component.css',
})
export class ReviewQueueComponent implements OnInit {
  private readonly reviewQueue = inject(ReviewQueueService);
  private readonly library = inject(DocumentLibraryService);
  private readonly destroyRef = inject(DestroyRef);

  protected readonly items = signal<ReviewItemDto[]>([]);
  protected readonly statusFilter = signal<'Pending' | 'Accepted' | 'Corrected' | 'Rejected' | ''>('Pending');
  protected readonly isLoading = signal(false);
  protected readonly errorMessage = signal<string | null>(null);
  protected readonly actionMessage = signal<string | null>(null);
  protected readonly submitting = signal(false);

  protected readonly selectedItem = signal<ReviewItemDto | null>(null);
  protected readonly selectedDetail = signal<DocumentDetail | null>(null);
  protected readonly selectedField = signal<ExtractedFieldDto | null>(null);

  protected readonly reviewerInput = signal('controller@hemou.local');
  protected readonly targetFieldName = signal('');
  protected readonly correctedValue = signal('');
  protected readonly decisionNote = signal('');

  protected readonly pdfUrl = computed(() => {
    const item = this.selectedItem();
    return item ? this.library.getInlinePdfUrl(item.documentId) : null;
  });

  protected readonly highlightPage = computed(() => this.selectedField()?.page ?? 1);
  protected readonly highlightBox = computed(() => this.selectedField()?.bbox ?? null);

  ngOnInit(): void {
    this.loadItems();
  }

  protected loadItems(): void {
    this.isLoading.set(true);
    this.errorMessage.set(null);

    this.reviewQueue
      .list({ page: 1, pageSize: 50, status: this.statusFilter() || undefined })
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (res) => {
          this.items.set(res.items);
          this.isLoading.set(false);
          if (res.items.length > 0 && !this.selectedItem()) {
            this.selectItem(res.items[0]);
          }
        },
        error: (err) => {
          this.errorMessage.set(mapKnowledgeHttpError(err));
          this.isLoading.set(false);
        },
      });
  }

  protected onStatusFilterChange(event: Event): void {
    this.statusFilter.set((event.target as HTMLSelectElement).value as 'Pending' | 'Accepted' | 'Corrected' | 'Rejected' | '');
    this.selectedItem.set(null);
    this.selectedDetail.set(null);
    this.selectedField.set(null);
    this.loadItems();
  }

  protected selectItem(item: ReviewItemDto): void {
    this.selectedItem.set(item);
    this.actionMessage.set(null);
    this.targetFieldName.set(item.fieldName ?? '');
    this.correctedValue.set('');
    this.decisionNote.set('');

    this.library
      .getDetail(item.documentId)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (detail) => {
          this.selectedDetail.set(detail);
          const matching = item.fieldName
            ? detail.extractedFields.find((f) => f.fieldName === item.fieldName)
            : detail.extractedFields[0];
          this.selectField(matching ?? null);
        },
        error: (err) => {
          this.errorMessage.set(mapKnowledgeHttpError(err));
        },
      });
  }

  protected selectField(field: ExtractedFieldDto | null): void {
    this.selectedField.set(field);
    if (field) {
      this.targetFieldName.set(field.fieldName);
      this.correctedValue.set(field.normalizedValue ?? field.value);
    }
  }

  protected onFieldInput(event: Event): void {
    this.targetFieldName.set((event.target as HTMLInputElement).value);
  }

  protected onCorrectedValueInput(event: Event): void {
    this.correctedValue.set((event.target as HTMLInputElement).value);
  }

  protected onNoteInput(event: Event): void {
    this.decisionNote.set((event.target as HTMLInputElement).value);
  }

  protected submitDecision(decision: ReviewDecisionAction): void {
    const item = this.selectedItem();
    if (!item || this.submitting()) {
      return;
    }

    this.submitting.set(true);
    this.errorMessage.set(null);
    this.actionMessage.set(null);

    this.reviewQueue
      .submitDecision(item.id, {
        decision,
        reviewer: this.reviewerInput(),
        correctedValue: decision === 'Correct' ? this.correctedValue().trim() : null,
        decisionNote: this.decisionNote().trim() || null,
        fieldName: this.targetFieldName().trim() || item.fieldName,
      })
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (updated) => {
          this.submitting.set(false);
          this.actionMessage.set(`Decision '${updated.decision}' recorded (${updated.status}).`);
          this.selectedItem.set(null);
          this.loadItems();
        },
        error: (err) => {
          this.submitting.set(false);
          this.errorMessage.set(mapKnowledgeHttpError(err));
        },
      });
  }
}
