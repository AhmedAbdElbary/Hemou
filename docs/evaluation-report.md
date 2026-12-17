# Evaluation Report (`v1.0.0`)

Hemou's quality gates run against the synthetic golden dataset [`eval/golden-dataset.json`](../eval/golden-dataset.json) (version `1.2.0`, 76 questions). The runner, metric definitions and thresholds are described in [ADR 0010](adr/0010-transactional-outbox-and-hash-chained-audit.md) and configured under `Hemou:Evaluation` ([configuration.md](configuration.md)).

## Dataset coverage

| Category | Questions | Category | Questions |
| :--- | ---: | :--- | ---: |
| US-1 | 24 | Abstention | 5 |
| US-2 | 8 | ACL | 5 |
| US-3 | 4 | Track B: API | 6 |
| US-4 | 3 | Track B: Code | 4 |
| US-5 | 3 | Track B: Routing | 5 |
| | | Track B: ACL | 4 |
| | | Track B: Graph (US-7) | 5 |

## Smoke run (deterministic, no LLM)

Executed on 2026-12-02 through `POST /api/eval/runs?mode=smoke` against the M11 benchmark stack (run `9651b3c5-3faa-4a26-9348-65e3e9415fe4`). Smoke mode uses frozen embeddings (`eval/fixtures/frozen-embeddings.json`), so results are reproducible and need no model server. The same gate runs in CI (`eval-smoke` job, `EvaluationSmokeIntegrationTests`).

| Metric | Value | Threshold | Outcome |
| :--- | ---: | ---: | :--- |
| `recall_at_10` | 1.00 | 0.85 | Passed |
| `mrr` | 1.00 | 0.70 | Passed |
| `context_precision` | 1.00 | 0.75 | Passed |
| `context_recall` | 1.00 | 0.85 | Passed |
| `citation_precision` | 1.00 | 0.90 | Passed |
| `abstention_accuracy` | 1.00 | 0.90 | Passed |
| `field_accuracy` | 1.00 | 0.95 | Passed |
| `unauthorized_results` | 0 | 0 | Passed |
| `reingest_unchanged_embedding_calls` | 0 | 0 | Passed |
| `latency_ms` (whole run) | 5,076 | n/a | Passed |
| `faithfulness` | n/a | 0.85 | Unmeasured |
| `relevance` | n/a | n/a | Unmeasured |
| `cpu_p95_ttft_seconds` | n/a | 8 | Unmeasured |
| `token_cost` | n/a | n/a | Unmeasured |
| `llm_judge_score` | n/a | n/a | Unmeasured |

`regressionDetected = false`.

## Interpretation

- Perfect smoke scores show the retrieval, citation, abstention and ACL **pipelines** behave as designed on a small synthetic corpus with frozen embeddings. They are not a claim about live model quality.
- LLM-dependent metrics are reported as `Unmeasured`, never as passed. A `full` run (`?mode=full`) with a live model is needed to score faithfulness and judge metrics.
- Live CPU TTFT could not be measured on the M11 benchmark host; see [capacity-and-sizing.md](capacity-and-sizing.md) §2.3 for the hardware limits and the earlier M7 measurement.

## Running the evaluation in a container

The API image does not ship the golden dataset or the sample corpus it references (`eval/` and `samples/`), so an in-container run returns `500` (`Could not locate evaluation file`). To run it from the Admin **Evaluation** page, mount both directories read-only into the API container at `/app/eval` and `/app/samples`. This is how the run above was produced. CI runs the same gate without containers.
