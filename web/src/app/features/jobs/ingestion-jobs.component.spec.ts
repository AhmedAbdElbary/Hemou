import { HttpErrorResponse } from '@angular/common/http';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { of, throwError } from 'rxjs';
import { vi } from 'vitest';
import { IngestionJobsService } from '../../core/knowledge/ingestion-jobs.service';
import { IngestionJobSummary, PagedResult } from '../../core/knowledge/knowledge.models';
import { IngestionJobsComponent } from './ingestion-jobs.component';

describe('IngestionJobsComponent', () => {
  let fixture: ComponentFixture<IngestionJobsComponent>;
  let listSpy: ReturnType<typeof vi.fn>;
  let startSpy: ReturnType<typeof vi.fn>;
  let reprocessSpy: ReturnType<typeof vi.fn>;

  const completedJob: IngestionJobSummary = {
    id: 'job-1',
    source: 'docs-dev',
    kind: 'FullSync',
    status: 'Completed',
    discovered: 5,
    processed: 4,
    skipped: 1,
    failed: 0,
    deleted: 0,
    embeddingCalls: 4,
    requestedAtUtc: '2026-12-01T00:00:00Z',
    startedAtUtc: '2026-12-01T00:00:01Z',
    heartbeatAtUtc: '2026-12-01T00:00:05Z',
    completedAtUtc: '2026-12-01T00:00:06Z',
    errorMessage: null,
  };

  beforeEach(async () => {
    vi.useFakeTimers();
    listSpy = vi.fn(() =>
      of<PagedResult<IngestionJobSummary>>({
        items: [completedJob],
        totalCount: 1,
        page: 1,
        pageSize: 50,
      }),
    );
    startSpy = vi.fn(() => of({ id: 'job-2' }));
    reprocessSpy = vi.fn(() => of({ jobIds: ['job-3'] }));

    await TestBed.configureTestingModule({
      imports: [IngestionJobsComponent],
      providers: [
        {
          provide: IngestionJobsService,
          useValue: { list: listSpy, start: startSpy, reprocess: reprocessSpy },
        },
      ],
    }).compileComponents();

    fixture = TestBed.createComponent(IngestionJobsComponent);
    fixture.detectChanges();
  });

  afterEach(() => {
    vi.useRealTimers();
  });

  it('polls while a job is Queued or Running and stops when Completed', () => {
    expect(listSpy).toHaveBeenCalledTimes(1);

    listSpy.mockReturnValueOnce(
      of({
        items: [{ ...completedJob, status: 'Running' }],
        totalCount: 1,
        page: 1,
        pageSize: 50,
      }),
    );
    const refreshBtn = fixture.nativeElement.querySelector('button.refresh-btn') as HTMLButtonElement;
    refreshBtn.click();
    fixture.detectChanges();
    expect(listSpy).toHaveBeenCalledTimes(2);

    // Next interval poll returns Completed -> polling stops
    vi.advanceTimersByTime(3000);
    expect(listSpy).toHaveBeenCalledTimes(3);

    vi.advanceTimersByTime(6000);
    expect(listSpy).toHaveBeenCalledTimes(3);
  });

  it('shows 409 conflict message when starting a duplicate job', () => {
    startSpy.mockReturnValueOnce(
      throwError(
        () =>
          new HttpErrorResponse({
            status: 409,
            statusText: 'Conflict',
            error: { title: 'Conflict', status: 409 },
          }),
      ),
    );

    const startBtn = fixture.nativeElement.querySelector('button.start-sync-btn') as HTMLButtonElement;
    startBtn.click();
    fixture.detectChanges();

    expect(fixture.nativeElement.querySelector('.alert.error')?.textContent).toContain(
      'An ingestion job is already running for this source',
    );
  });
});
