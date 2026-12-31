import { CommonModule } from '@angular/common';
import { Component, inject, OnInit, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { EvalComparisonDto, EvalRunSummaryDto, EvaluationService } from '../../core/evaluation/evaluation.service';

@Component({
  selector: 'app-eval-dashboard',
  standalone: true,
  imports: [CommonModule, FormsModule],
  template: `
    <section class="workspace">
      <header class="page-heading">
        <div>
          <h1>Evaluation Dashboard</h1>
          <p>Track quality metrics across runs and compare for regressions.</p>
        </div>
        <button type="button" class="btn primary" [disabled]="running()" (click)="runSmoke()" data-testid="eval-run-smoke-btn">
          {{ running() ? 'Running...' : 'Run Smoke Eval' }}
        </button>
      </header>

      <div class="surface table-scroll" tabindex="0" role="region" aria-label="Evaluation runs">
      <table class="eval-table" data-testid="eval-runs-table">
        <thead>
          <tr>
            <th>Run At</th>
            <th>Mode</th>
            <th>Model</th>
            <th>Dataset</th>
            <th>Regression</th>
            <th>Metrics</th>
          </tr>
        </thead>
        <tbody>
          @for (run of runs(); track run.id) {
            <tr [class.regressed]="run.regressionDetected">
              <td>{{ run.runAtUtc }}</td>
              <td>{{ run.mode }}</td>
              <td>{{ run.modelName }}</td>
              <td>{{ run.datasetVersion }}</td>
              <td>{{ run.regressionDetected ? 'Regression' : 'Clean' }}</td>
              <td class="metric-chips">
                @for (m of run.metrics; track m.name) {
                  <span
                    class="metric-chip"
                    [class.passed]="m.outcome === 'Passed'"
                    [class.failed]="m.outcome === 'Failed'"
                    [class.unmeasured]="m.outcome === 'Unmeasured'"
                    [class.diagnostic]="m.outcome === 'Diagnostic'">
                    {{ m.name }}: {{ m.value !== null && m.value !== undefined ? (m.value | number:'1.2-2') : m.outcome }}
                    @if (m.outcome === 'Diagnostic') { (Diagnostic) }
                  </span>
                }
              </td>
            </tr>
          }
        </tbody>
      </table>
      </div>

      @if (runs().length >= 2) {
        <div class="surface compare-controls">
          <select [(ngModel)]="baselineId" aria-label="Baseline run" data-testid="eval-baseline-select">
            @for (r of runs(); track r.id) {
              <option [value]="r.id">{{ r.mode }} - {{ r.runAtUtc }}</option>
            }
          </select>
          <select [(ngModel)]="candidateId" aria-label="Candidate run" data-testid="eval-candidate-select">
            @for (r of runs(); track r.id) {
              <option [value]="r.id">{{ r.mode }} - {{ r.runAtUtc }}</option>
            }
          </select>
          <button type="button" class="btn" (click)="compareSelected()" data-testid="eval-compare-btn">Compare</button>
        </div>
      }

      @if (comparison()) {
        <div class="comparison-panel" data-testid="eval-comparison-panel">
          <h2>Run Comparison</h2>
          <div class="surface table-scroll" tabindex="0" role="region" aria-label="Run comparison">
          <table class="eval-table">
            <thead>
              <tr>
                <th>Metric</th>
                <th>Baseline</th>
                <th>Candidate</th>
                <th>Delta</th>
              </tr>
            </thead>
            <tbody>
              @for (d of comparison()!.deltas; track d.name) {
                <tr [class.regressed]="d.candidateOutcome === 'Failed'">
                  <td>{{ d.name }}</td>
                  <td>{{ d.baselineValue ?? d.baselineOutcome }}</td>
                  <td>{{ d.candidateValue ?? d.candidateOutcome }}</td>
                  <td>{{ d.delta ?? '-' }}</td>
                </tr>
              }
            </tbody>
          </table>
          </div>
        </div>
      }
    </section>
  `,
  styles: [`
    .regressed { background: var(--danger-bg); }
    .metric-chips { min-width: 260px; }
    .metric-chip { display: inline-block; margin: 0 4px 4px 0; padding: 3px 8px; border-radius: 6px; font-size: 0.75rem; font-weight: 600; }
    .metric-chip.passed { background: var(--success-bg); color: var(--success); }
    .metric-chip.failed { background: var(--danger-bg); color: var(--danger); }
    .metric-chip.unmeasured { background: var(--tint); color: var(--muted); }
    .metric-chip.diagnostic { background: var(--warning-bg); color: var(--warning); }
    .compare-controls { display: flex; flex-wrap: wrap; gap: 12px; padding: var(--panel-pad); margin-top: var(--section-gap); }
    .compare-controls select { flex: 1 1 220px; min-width: 0; max-width: 100%; }
    .comparison-panel { margin-top: var(--section-gap); }
    .comparison-panel h2 { margin-bottom: 12px; }
    h2 { padding-left: 10px; border-left: 4px solid var(--accent); font-size: 1.05rem; }
  `],
})
export class EvalDashboardComponent implements OnInit {
  private readonly evalService = inject(EvaluationService);

  protected readonly runs = signal<EvalRunSummaryDto[]>([]);
  protected readonly comparison = signal<EvalComparisonDto | null>(null);
  protected readonly running = signal(false);

  protected baselineId = '';
  protected candidateId = '';

  ngOnInit(): void {
    this.loadRuns();
  }

  protected loadRuns(): void {
    this.evalService.listRuns().subscribe((rows) => {
      this.runs.set(rows);
      if (rows.length >= 2 && !this.baselineId) {
        this.baselineId = rows[1].id;
        this.candidateId = rows[0].id;
      }
    });
  }

  protected runSmoke(): void {
    this.running.set(true);
    this.evalService.runEval('smoke').subscribe({
      next: () => {
        this.running.set(false);
        this.loadRuns();
      },
      error: () => this.running.set(false),
    });
  }

  protected compareSelected(): void {
    if (!this.baselineId || !this.candidateId) return;
    this.evalService.compare(this.baselineId, this.candidateId).subscribe((res) => {
      this.comparison.set(res);
    });
  }
}
