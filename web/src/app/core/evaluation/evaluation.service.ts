import { HttpClient, HttpParams } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { Observable } from 'rxjs';
import { environment } from '../../../environments/environment';

export interface EvalMetricDto {
  name: string;
  value?: number | null;
  threshold?: number | null;
  outcome: 'Passed' | 'Failed' | 'Unmeasured' | 'Diagnostic';
  note?: string | null;
}

export interface EvalRunSummaryDto {
  id: string;
  runAtUtc: string;
  mode: string;
  datasetVersion: string;
  modelName: string;
  promptVersion: string;
  indexVersion: string;
  status: string;
  regressionDetected: boolean;
  metrics: EvalMetricDto[];
}

export interface MetricDeltaDto {
  name: string;
  baselineValue?: number | null;
  candidateValue?: number | null;
  delta?: number | null;
  baselineOutcome: string;
  candidateOutcome: string;
}

export interface EvalComparisonDto {
  baseline: EvalRunSummaryDto;
  candidate: EvalRunSummaryDto;
  deltas: MetricDeltaDto[];
}

@Injectable({ providedIn: 'root' })
export class EvaluationService {
  private readonly http = inject(HttpClient);
  private readonly baseUrl = `${environment.apiBaseUrl}/api/eval`;

  listRuns(limit = 50): Observable<EvalRunSummaryDto[]> {
    return this.http.get<EvalRunSummaryDto[]>(`${this.baseUrl}/runs`, {
      params: new HttpParams().set('limit', String(limit)),
    });
  }

  runEval(mode: 'smoke' | 'full' = 'smoke'): Observable<EvalRunSummaryDto> {
    return this.http.post<EvalRunSummaryDto>(`${this.baseUrl}/runs`, null, {
      params: new HttpParams().set('mode', mode),
    });
  }

  compare(baselineId: string, candidateId: string): Observable<EvalComparisonDto> {
    return this.http.get<EvalComparisonDto>(`${this.baseUrl}/runs/compare`, {
      params: new HttpParams().set('baselineId', baselineId).set('candidateId', candidateId),
    });
  }
}
