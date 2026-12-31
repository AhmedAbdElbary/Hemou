import { expect, test } from '@playwright/test';
import { setupMockOidc, signInWithMockOidc } from './oidc-auth.fixture';

test('M6: Admin views & exports audit log, verifies chain, inspects eval comparison, and sends traceparent', async ({ page }) => {
  await setupMockOidc(page, ['Admin', 'Reader'], 'admin-e2e');

  let sawTraceparent = false;
  let exportedCsv = false;

  await page.route('**/api/chat/conversations', (route) =>
    route.fulfill({ status: 200, contentType: 'application/json', body: '[]' }),
  );

  await page.route('**/api/audit/verify', (route) => {
    if (route.request().headers()['traceparent']) {
      sawTraceparent = true;
    }
    return route.fulfill({
      status: 200,
      contentType: 'application/json',
      body: JSON.stringify({
        status: 'Valid',
        message: 'chain valid',
        checkedEntries: 2,
        missingPayloads: 0,
      }),
    });
  });

  await page.route('**/api/audit/export*', (route) => {
    exportedCsv = true;
    return route.fulfill({
      status: 200,
      contentType: 'text/csv',
      body: 'sequence_number,id,actor_principal\n1,e-1,user:admin\n',
    });
  });

  await page.route('**/api/audit', (route) =>
    route.fulfill({
      status: 200,
      contentType: 'application/json',
      body: JSON.stringify([
        {
          sequenceNumber: 1,
          id: '11111111-1111-1111-1111-111111111111',
          occurredAtUtc: '2026-12-01T10:00:00Z',
          actorPrincipal: 'user:admin-e2e',
          actionType: 'ChatTurnCompleted',
          correlationId: 'corr-1',
          resourceId: 'conversation:1',
          payloadDigest: 'a'.repeat(64),
          prevHash: '0'.repeat(64),
          entryHash: 'b'.repeat(64),
          chainVersion: 1,
        },
      ]),
    }),
  );

  await page.route('**/api/eval/runs/compare*', (route) =>
    route.fulfill({
      status: 200,
      contentType: 'application/json',
      body: JSON.stringify({
        baseline: { id: 'run-1', runAtUtc: '2026-12-01T09:00:00Z', mode: 'Smoke', datasetVersion: '1.0.0', modelName: 'frozen', promptVersion: 'v1', indexVersion: 'docs-v1', status: 'Completed', regressionDetected: false, metrics: [] },
        candidate: { id: 'run-2', runAtUtc: '2026-12-01T10:00:00Z', mode: 'Smoke', datasetVersion: '1.0.0', modelName: 'frozen', promptVersion: 'v1', indexVersion: 'docs-v1', status: 'Completed', regressionDetected: false, metrics: [] },
        deltas: [
          { name: 'recall_at_10', baselineValue: 0.90, candidateValue: 0.95, delta: 0.05, baselineOutcome: 'Passed', candidateOutcome: 'Passed' },
        ],
      }),
    }),
  );

  await page.route('**/api/eval/runs*', (route) =>
    route.fulfill({
      status: 200,
      contentType: 'application/json',
      body: JSON.stringify([
        {
          id: 'run-2',
          runAtUtc: '2026-12-01T10:00:00Z',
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
          ],
        },
        {
          id: 'run-1',
          runAtUtc: '2026-12-01T09:00:00Z',
          mode: 'Smoke',
          datasetVersion: '1.0.0',
          modelName: 'frozen-embeddings-smoke',
          promptVersion: 'v1',
          indexVersion: 'docs-v1',
          status: 'Completed',
          regressionDetected: false,
          metrics: [
            { name: 'recall_at_10', value: 0.90, threshold: 0.85, outcome: 'Passed' },
          ],
        },
      ]),
    }),
  );

  await signInWithMockOidc(page, 'admin-e2e');

  await page.getByRole('button', { name: 'More', exact: true }).click();
  await page.getByRole('link', { name: 'Audit' }).click();
  await expect(page.getByTestId('audit-chain-badge')).toContainText('chain valid');
  await expect(page.getByTestId('audit-table')).toContainText('ChatTurnCompleted');
  await page.getByTestId('audit-export-csv').click();
  await expect.poll(() => exportedCsv).toBe(true);
  expect(sawTraceparent).toBe(true);

  await page.getByRole('button', { name: 'More', exact: true }).click();
  await page.getByRole('link', { name: 'Evaluation' }).click();
  await expect(page.getByTestId('eval-runs-table')).toContainText('faithfulness: Unmeasured');
  await page.getByTestId('eval-compare-btn').click();
  await expect(page.getByTestId('eval-comparison-panel')).toContainText('recall_at_10');
});
