import { HttpClient } from '@angular/common/http';
import {
  Component,
  ElementRef,
  computed,
  effect,
  inject,
  input,
  signal,
  viewChild,
} from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { environment } from '../../../environments/environment';
import { I18nService } from '../../core/i18n/i18n.service';
import { BoundingBoxDto } from '../../core/knowledge/knowledge.models';

@Component({
  selector: 'app-pdf-region-viewer',
  templateUrl: './pdf-region-viewer.component.html',
  styleUrl: './pdf-region-viewer.component.css',
})
export class PdfRegionViewerComponent {
  private readonly http = inject(HttpClient, { optional: true });
  protected readonly i18n = inject(I18nService);
  readonly pdfUrl = input<string | null>(null);
  readonly pageNumber = input<number>(1);
  readonly highlightBox = input<BoundingBoxDto | null>(null);

  protected readonly canvasRef = viewChild<ElementRef<HTMLCanvasElement>>('pdfCanvas');
  protected readonly renderError = signal<string | null>(null);
  protected readonly isRendering = signal(false);

  protected readonly overlayStyle = computed(() => {
    const box = this.highlightBox();
    if (!box) {
      return null;
    }

    const leftPct = Math.max(0, Math.min(1, box.left)) * 100;
    const widthPct = Math.max(0, Math.min(1, box.right - box.left)) * 100;
    const topPct = Math.max(0, Math.min(1, 1 - box.top)) * 100;
    const heightPct = Math.max(0, Math.min(1, box.top - box.bottom)) * 100;

    return {
      left: `${leftPct}%`,
      top: `${topPct}%`,
      width: `${widthPct}%`,
      height: `${heightPct}%`,
    };
  });

  constructor() {
    effect(() => {
      const url = this.pdfUrl();
      const pageNum = this.pageNumber();
      const canvasEl = this.canvasRef()?.nativeElement;
      if (!url || !canvasEl) {
        return;
      }

      void this.renderPage(url, pageNum, canvasEl);
    });
  }

  private async renderPage(
    url: string,
    pageNum: number,
    canvas: HTMLCanvasElement,
  ): Promise<void> {
    this.isRendering.set(true);
    this.renderError.set(null);

    try {
      const pdfjsLib = await import('pdfjs-dist');
      pdfjsLib.GlobalWorkerOptions.workerSrc =
        typeof document !== 'undefined' && document.baseURI
          ? new URL('assets/pdf.worker.min.mjs', document.baseURI).toString()
          : '/assets/pdf.worker.min.mjs';

      const loadingTask =
        environment.demoMode && this.http
          ? pdfjsLib.getDocument({
              data: new Uint8Array(
                await firstValueFrom(this.http.get(url, { responseType: 'arraybuffer' })),
              ),
            })
          : pdfjsLib.getDocument({ url });
      const pdf = await loadingTask.promise;
      const safePage = Math.max(1, Math.min(pageNum, pdf.numPages));
      const page = await pdf.getPage(safePage);

      const viewport = page.getViewport({ scale: 1.1 });
      canvas.width = viewport.width;
      canvas.height = viewport.height;

      const context = canvas.getContext('2d');
      if (!context) {
        this.renderError.set(this.i18n.t('preview.pdfCanvasUnavailable'));
        return;
      }

      await page.render({ canvas, canvasContext: context, viewport }).promise;
    } catch {
      this.renderError.set(this.i18n.t('preview.pdfRenderFailed'));
    } finally {
      this.isRendering.set(false);
    }
  }
}
