import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { describe, expect, it } from 'vitest';
import { EvalDashboardComponent } from './eval-dashboard.component';

describe('EvalDashboardComponent', () => {
  it('distinguishes Passed, Unmeasured, and Diagnostic metrics', () => {
    TestBed.configureTestingModule({
      imports: [EvalDashboardComponent],
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });

    const fixture = TestBed.createComponent(EvalDashboardComponent);
    fixture.detectChanges();

    const httpMock = TestBed.inject(HttpTestingController);
    const runsReq = httpMock.expectOne((r) => r.url.includes('/api/eval/runs'));
    runsReq.flush([
      {
        id: 'run-1',
        runAtUtc: '2026-12-01T00:00:00Z',
        mode: 'Smoke',
        datasetVersion: '1.0.0',
        modelName: 'frozen-embeddings-smoke',
        promptVersion: 'v1',
        indexVersion: 'docs-v1',
        status: 'Completed',
        regressionDetected: false,
        metrics: [
          { name: 'recall_at_10', value: 0.95, threshold: 0.85, outcome: 'Passed' },
          { name: 'faithfulness', value: null, threshold: 0.85, outcome: 'Unmeasured' },
          { name: 'llm_judge_score', value: 0.88, threshold: null, outcome: 'Diagnostic' },
        ],
      },
    ]);

    fixture.detectChanges();
    const text = fixture.nativeElement.textContent as string;
    expect(text).toContain('recall_at_10: 0.95');
    expect(text).toContain('faithfulness: Unmeasured');
    expect(text).toContain('llm_judge_score: 0.88');
    expect(text).toContain('(Diagnostic)');
    httpMock.verify();
  });
});
