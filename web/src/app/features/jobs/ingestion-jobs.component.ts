import { DatePipe } from '@angular/common';
import { Component, DestroyRef, OnInit, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { environment } from '../../../environments/environment';
import { IngestionJobsService } from '../../core/knowledge/ingestion-jobs.service';
import { IngestionJobSummary, mapKnowledgeHttpError } from '../../core/knowledge/knowledge.models';

@Component({
  selector: 'app-ingestion-jobs',
  imports: [DatePipe],
  templateUrl: './ingestion-jobs.component.html',
  styleUrl: './ingestion-jobs.component.css',
})
export class IngestionJobsComponent implements OnInit {
  private readonly jobsService = inject(IngestionJobsService);
  private readonly destroyRef = inject(DestroyRef);
  private pollTimer: ReturnType<typeof setInterval> | null = null;

  protected readonly jobs = signal<IngestionJobSummary[]>([]);
  protected readonly isLoading = signal(false);
  protected readonly errorMessage = signal<string | null>(null);
  protected readonly statusMessage = signal<string | null>(null);
  protected readonly sourceInput = signal('docs-dev');
  protected readonly onlyOutdated = signal(true);

  constructor() {
    this.destroyRef.onDestroy(() => this.stopPolling());
  }

  ngOnInit(): void {
    this.loadJobs();
  }

  protected loadJobs(): void {
    this.isLoading.set(true);
    this.errorMessage.set(null);

    this.jobsService
      .list(1, 50)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (res) => {
          this.jobs.set(res.items);
          this.isLoading.set(false);
          this.syncPolling(res.items);
        },
        error: (err) => {
          this.errorMessage.set(mapKnowledgeHttpError(err));
          this.isLoading.set(false);
          this.stopPolling();
        },
      });
  }

  protected onSourceInput(event: Event): void {
    this.sourceInput.set((event.target as HTMLInputElement).value);
  }

  protected onOnlyOutdatedChange(event: Event): void {
    this.onlyOutdated.set((event.target as HTMLInputElement).checked);
  }

  protected startSync(): void {
    const source = this.sourceInput().trim();
    if (!source) {
      return;
    }

    this.errorMessage.set(null);
    this.statusMessage.set(null);

    this.jobsService
      .start({ source })
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (res) => {
          this.statusMessage.set(`Started ingestion job ${res.id} for '${source}'.`);
          this.loadJobs();
        },
        error: (err) => {
          this.errorMessage.set(mapKnowledgeHttpError(err));
        },
      });
  }

  protected reprocess(): void {
    const source = this.sourceInput().trim() || null;
    this.errorMessage.set(null);
    this.statusMessage.set(null);

    this.jobsService
      .reprocess({ source, onlyOutdated: this.onlyOutdated() })
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (res) => {
          this.statusMessage.set(
            res.jobIds.length > 0
              ? `Queued ${res.jobIds.length} reprocess job(s).`
              : 'No documents required reprocessing.',
          );
          this.loadJobs();
        },
        error: (err) => {
          this.errorMessage.set(mapKnowledgeHttpError(err));
        },
      });
  }

  private syncPolling(items: IngestionJobSummary[]): void {
    const hasActive = items.some((j) => j.status === 'Queued' || j.status === 'Running');
    if (hasActive && this.pollTimer === null) {
      this.pollTimer = setInterval(() => this.loadJobs(), environment.jobsPollIntervalMs);
    } else if (!hasActive) {
      this.stopPolling();
    }
  }

  private stopPolling(): void {
    if (this.pollTimer !== null) {
      clearInterval(this.pollTimer);
      this.pollTimer = null;
    }
  }
}
