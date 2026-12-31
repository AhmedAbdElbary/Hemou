import { HttpClient } from '@angular/common/http';
import { Component, DestroyRef, inject, output, signal } from '@angular/core';
import { environment } from '../../../../environments/environment';
import { I18nService } from '../../../core/i18n/i18n.service';

export interface UploadDocumentResponse {
  jobId: string;
  documentId: string;
  fileName: string;
  detectedMimeType: string;
  declaredExtension: string;
  detectedFormat: string;
  status: string;
}

export interface UploadJobProgress {
  id: string;
  status: string;
  processed: number;
  failed: number;
  errorMessage?: string | null;
}

@Component({
  selector: 'app-document-upload',
  template: `
    <section
      class="upload-dropzone"
      [class.drag-over]="isDragOver()"
      (dragover)="onDragOver($event)"
      (dragleave)="onDragLeave($event)"
      (drop)="onDrop($event)">
      <div>
        <h2>{{ i18n.t('upload.heading') }}</h2>
        <p>{{ i18n.t('upload.dropHint') }}</p>
      </div>
      <label class="upload-btn">
        {{ i18n.t('upload.chooseFile') }}
        <input type="file" class="file-input" (change)="onFileSelected($event)" />
      </label>

      @if (isUploading()) {
        <p class="upload-status">{{ i18n.t('upload.uploading') }}</p>
      }

      @if (uploadResult(); as res) {
        <div class="upload-feedback" role="status">
          <span><strong>{{ i18n.t('upload.detectedType') }}:</strong> {{ res.detectedFormat }} ({{ res.detectedMimeType }})</span>
          <span><strong>{{ i18n.t('upload.jobStatus') }}:</strong> {{ jobStatus() ?? res.status }}</span>
        </div>
      }

      @if (errorMessage(); as err) {
        <p class="upload-error" role="alert">{{ err }}</p>
      }
    </section>
  `,
  styles: `
    .upload-dropzone {
      display: flex;
      flex-wrap: wrap;
      align-items: center;
      justify-content: space-between;
      gap: 12px;
      border: 2px dashed #8fa3c4;
      border-radius: var(--radius);
      padding: 16px 20px;
      margin-bottom: 16px;
      background: radial-gradient(#c5d2ea 1px, transparent 1px) 0 0 / 16px 16px, var(--paper);
      overflow-wrap: anywhere;
    }
    .upload-dropzone h2 {
      margin: 0;
      font-size: 1rem;
    }
    .upload-dropzone p {
      margin: 4px 0 0;
      color: var(--muted);
    }
    .upload-dropzone.drag-over {
      border-color: var(--accent);
      background-color: var(--tint);
    }
    .upload-btn {
      position: relative;
      display: inline-block;
      padding: 8px 16px;
      background: var(--accent);
      color: #fff;
      border-radius: 8px;
      font-weight: 600;
      cursor: pointer;
    }
    .upload-btn:focus-within {
      outline: 3px solid var(--ink);
      outline-offset: 2px;
    }
    .file-input {
      position: absolute;
      width: 1px;
      height: 1px;
      opacity: 0;
    }
    .upload-feedback {
      flex-basis: 100%;
      display: flex;
      flex-wrap: wrap;
      gap: 4px 24px;
      font-size: 0.875rem;
    }
    .upload-dropzone .upload-error {
      margin: 8px 0 0;
      color: var(--danger);
    }
  `,
})
export class DocumentUploadComponent {
  private readonly http = inject(HttpClient);
  private readonly destroyRef = inject(DestroyRef);
  protected readonly i18n = inject(I18nService);

  readonly uploaded = output<UploadDocumentResponse>();

  protected readonly isDragOver = signal(false);
  protected readonly isUploading = signal(false);
  protected readonly uploadResult = signal<UploadDocumentResponse | null>(null);
  protected readonly jobStatus = signal<string | null>(null);
  protected readonly errorMessage = signal<string | null>(null);

  private pollTimer: ReturnType<typeof setInterval> | null = null;

  constructor() {
    this.destroyRef.onDestroy(() => this.stopPolling());
  }

  protected onDragOver(event: DragEvent): void {
    event.preventDefault();
    this.isDragOver.set(true);
  }

  protected onDragLeave(event: DragEvent): void {
    event.preventDefault();
    this.isDragOver.set(false);
  }

  protected onDrop(event: DragEvent): void {
    event.preventDefault();
    this.isDragOver.set(false);
    const file = event.dataTransfer?.files?.item(0);
    if (file) {
      this.uploadFile(file);
    }
  }

  protected onFileSelected(event: Event): void {
    const input = event.target as HTMLInputElement;
    const file = input.files?.item(0);
    if (file) {
      this.uploadFile(file);
    }
    input.value = '';
  }

  uploadFile(file: File): void {
    this.stopPolling();
    this.isUploading.set(true);
    this.errorMessage.set(null);
    this.uploadResult.set(null);
    this.jobStatus.set(null);

    const form = new FormData();
    form.append('file', file, file.name);

    this.http
      .post<UploadDocumentResponse>(`${environment.apiBaseUrl}/api/ingestion/uploads`, form)
      .subscribe({
        next: (res) => {
          this.isUploading.set(false);
          this.uploadResult.set(res);
          this.jobStatus.set(res.status);
          this.uploaded.emit(res);
          if (res.status === 'Queued' || res.status === 'Running') {
            this.startPolling(res.jobId);
          }
        },
        error: () => {
          this.isUploading.set(false);
          this.errorMessage.set(this.i18n.t('upload.failed'));
        },
      });
  }

  private startPolling(jobId: string): void {
    this.pollTimer = setInterval(() => {
      this.http
        .get<UploadJobProgress>(`${environment.apiBaseUrl}/api/ingestion/jobs/${jobId}`)
        .subscribe({
          next: (job) => {
            this.jobStatus.set(job.status);
            if (job.status === 'Completed' || job.status === 'Failed') {
              this.stopPolling();
            }
          },
          error: () => this.stopPolling(),
        });
    }, environment.jobsPollIntervalMs);
  }

  private stopPolling(): void {
    if (this.pollTimer !== null) {
      clearInterval(this.pollTimer);
      this.pollTimer = null;
    }
  }
}
