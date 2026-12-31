import {
  Component,
  ElementRef,
  afterRenderEffect,
  computed,
  effect,
  inject,
  input,
  output,
  signal,
  viewChild,
} from '@angular/core';
import { DomSanitizer, SafeHtml } from '@angular/platform-browser';
import { environment } from '../../../../environments/environment';
import { CitationEventDto } from '../../../core/chat/chat-stream-event';
import { ConversationService, DocumentPreviewDto } from '../../../core/chat/conversation.service';
import { I18nService } from '../../../core/i18n/i18n.service';
import { DocumentLibraryService } from '../../../core/knowledge/document-library.service';
import { BoundingBoxDto } from '../../../core/knowledge/knowledge.models';
import { sanitizeMarkdownToHtml } from '../../../core/security/markdown-sanitizer';
import { PdfRegionViewerComponent } from '../../../shared/pdf-region-viewer/pdf-region-viewer.component';

@Component({
  selector: 'app-source-preview-drawer',
  imports: [PdfRegionViewerComponent],
  templateUrl: './source-preview-drawer.component.html',
  styleUrl: './source-preview-drawer.component.css',
})
export class SourcePreviewDrawerComponent {
  private readonly conversationService = inject(ConversationService);
  private readonly documentLibrary = inject(DocumentLibraryService, { optional: true });
  private readonly sanitizer = inject(DomSanitizer);
  protected readonly i18n = inject(I18nService);

  readonly citation = input<CitationEventDto | null>(null);
  readonly documentId = input<string | null>(null);
  readonly closed = output<void>();

  protected readonly drawerEl = viewChild<ElementRef<HTMLDialogElement>>('drawerEl');
  protected readonly closeBtn = viewChild<ElementRef<HTMLButtonElement>>('closeBtn');
  protected readonly preview = signal<DocumentPreviewDto | null>(null);
  protected readonly loading = signal(false);
  protected readonly error = signal<string | null>(null);

  protected readonly activeDocumentId = computed(
    () => this.citation()?.documentId ?? this.documentId() ?? null,
  );

  protected readonly isOpen = computed(() => this.activeDocumentId() !== null);

  protected readonly pdfUrl = computed(() => {
    const p = this.preview();
    return p && p.previewKind === 'pdf'
      ? this.conversationService.getDownloadUrl(p.id, true)
      : null;
  });

  protected readonly downloadUrl = computed(() => {
    const id = this.activeDocumentId();
    return id ? this.conversationService.getDownloadUrl(id, false) : '#';
  });

  protected readonly pageNumber = computed(() => this.citation()?.page ?? 1);

  protected readonly highlightBox = computed<BoundingBoxDto | null>(() => {
    const c = this.citation();
    if (
      !c ||
      c.bboxLeft == null ||
      c.bboxBottom == null ||
      c.bboxRight == null ||
      c.bboxTop == null
    ) {
      return null;
    }
    return {
      left: c.bboxLeft,
      bottom: c.bboxBottom,
      right: c.bboxRight,
      top: c.bboxTop,
      pageWidthPdfUnits: 1,
      pageHeightPdfUnits: 1,
    };
  });

  protected readonly sanitizedMarkdownHtml = computed<SafeHtml>(() => {
    const p = this.preview();
    if (!p || p.previewKind !== 'markdown' || !p.textContent) {
      return '';
    }
    const cleanHtml = sanitizeMarkdownToHtml(p.textContent);
    return this.sanitizer.bypassSecurityTrustHtml(cleanHtml);
  });

  constructor() {
    afterRenderEffect(() => {
      const dialog = this.drawerEl()?.nativeElement;
      if (dialog && !dialog.open) {
        dialog.showModal();
        this.closeBtn()?.nativeElement.focus();
      }
    });

    effect((onCleanup) => {
      const docId = this.activeDocumentId();
      if (!docId) {
        this.preview.set(null);
        this.error.set(null);
        return;
      }

      this.loading.set(true);
      this.error.set(null);
      const sub = this.conversationService.getDocumentPreview(docId).subscribe({
        next: (dto) => {
          this.preview.set(dto);
          this.loading.set(false);
        },
        error: () => {
          this.preview.set(null);
          this.error.set(this.i18n.t('preview.unavailable'));
          this.loading.set(false);
        },
      });

      onCleanup(() => sub.unsubscribe());
    });
  }

  protected onDownloadClick(event: MouseEvent): void {
    if (!environment.demoMode || !this.documentLibrary) {
      return;
    }

    const docId = this.activeDocumentId();
    if (!docId) {
      return;
    }

    event.preventDefault();
    const fileName = this.preview()?.fileName ?? `${docId}.txt`;
    this.documentLibrary.download(docId).subscribe({
      next: (blob) => {
        const objectUrl = URL.createObjectURL(blob);
        const anchor = document.createElement('a');
        anchor.href = objectUrl;
        anchor.download = fileName;
        anchor.click();
        setTimeout(() => URL.revokeObjectURL(objectUrl), 1000);
      },
      error: () => undefined,
    });
  }

  protected close(): void {
    this.drawerEl()?.nativeElement.close();
    this.closed.emit();
  }

  protected onKeydown(event: KeyboardEvent): void {
    if (event.key === 'Escape') {
      event.preventDefault();
      event.stopPropagation();
      this.close();
      return;
    }

    if (event.key === 'Tab') {
      const container = this.drawerEl()?.nativeElement;
      if (!container) {
        return;
      }

      const focusables = Array.from(
        container.querySelectorAll<HTMLElement>(
          'a[href], button:not([disabled]), input:not([disabled]), select:not([disabled]), textarea:not([disabled]), [tabindex]:not([tabindex="-1"])',
        ),
      ).filter((el) => !el.hasAttribute('disabled') && el.getAttribute('aria-hidden') !== 'true');

      if (focusables.length === 0) {
        return;
      }

      const first = focusables[0];
      const last = focusables[focusables.length - 1];

      if (event.shiftKey && document.activeElement === first) {
        event.preventDefault();
        last.focus();
      } else if (!event.shiftKey && document.activeElement === last) {
        event.preventDefault();
        first.focus();
      }
    }
  }
}
