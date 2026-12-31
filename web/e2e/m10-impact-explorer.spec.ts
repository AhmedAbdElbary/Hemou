import { expect, test } from '@playwright/test';
import { setupMockOidc, signInWithMockOidc } from './oidc-auth.fixture';

const CONVERSATION_ID = '33333333-3333-3333-3333-333333333333';
const ORDER_PLACED_ID = '0a000000-0000-0000-0000-000000000001';
const ORDER_SERVICE_ID = '0a000000-0000-0000-0000-000000000002';
const BILLING_SERVICE_ID = '0a000000-0000-0000-0000-000000000003';
const NOTIFICATION_WORKER_ID = '0a000000-0000-0000-0000-000000000004';
const EDGE_ID = '0e000000-0000-0000-0000-000000000001';
const COMMIT_SHA = 'f00dbabe1234567890abcdef1234567890abcdef';
const MAX_DEPTH = 3;

function sseBody(events: Array<{ type: string; data: Record<string, unknown> }>): string {
  return events.map((e) => `event: ${e.type}\ndata: ${JSON.stringify(e.data)}\n\n`).join('');
}

const orderPlaced = {
  id: ORDER_PLACED_ID,
  canonicalKey: 'asyncapi:order-service/OrderPlaced',
  kind: 'EventMessage',
  displayName: 'OrderPlaced',
  provenance: 'declared',
  confidence: 1,
};

const service = (id: string, name: string, provenance: string, hop: number) => ({
  id,
  canonicalKey: `service:${name}`,
  kind: 'Service',
  displayName: name,
  provenance,
  confidence: provenance === 'declared' ? 1 : 0.6,
  hop,
});

const evidence = { repository: 'order-service', path: 'src/Orders/OrderPublisher.cs', commitSha: COMMIT_SHA, startLine: 12, endLine: 18 };

const edges = [
  { id: EDGE_ID, fromNodeId: ORDER_SERVICE_ID, toNodeId: ORDER_PLACED_ID, kind: 'Publishes', protocol: 'kafka', provenance: 'declared', confidence: 1, evidence },
  {
    id: '0e000000-0000-0000-0000-000000000002',
    fromNodeId: BILLING_SERVICE_ID,
    toNodeId: ORDER_PLACED_ID,
    kind: 'Subscribes',
    protocol: 'kafka',
    provenance: 'inferred',
    confidence: 0.6,
    evidence: { ...evidence, repository: 'billing-service', path: 'src/Billing/OrderPlacedHandler.cs' },
  },
  {
    id: '0e000000-0000-0000-0000-000000000003',
    fromNodeId: NOTIFICATION_WORKER_ID,
    toNodeId: ORDER_PLACED_ID,
    kind: 'Subscribes',
    protocol: 'kafka',
    provenance: 'unresolved',
    confidence: 0.3,
    evidence: { ...evidence, repository: 'notification-worker', path: 'worker/consumer.ts' },
  },
];

function impact(direction: string, depth: number): Record<string, unknown> {
  const truncated = depth >= MAX_DEPTH;
  return {
    start: { ...orderPlaced, hop: 0 },
    direction,
    requestedDepth: depth,
    appliedDepth: depth,
    maxDepth: MAX_DEPTH,
    nodes: [
      { ...orderPlaced, hop: 0 },
      service(ORDER_SERVICE_ID, 'order-service', 'declared', 1),
      service(BILLING_SERVICE_ID, 'billing-service', 'inferred', 1),
      service(NOTIFICATION_WORKER_ID, 'notification-worker', 'unresolved', 2),
    ],
    edges,
    truncated,
    truncationReason: truncated ? 'nodes' : null,
  };
}

test('US-7: OrderPlaced impact from a cited chat answer and the Impact Explorer', async ({ page }) => {
  await setupMockOidc(page, ['Engineer', 'Reader'], 'eng-e2e');
  const impactRequests: URLSearchParams[] = [];

  await page.route('**/api/chat/conversations', (route) => route.fulfill({ json: [] }));
  await page.route('**/api/graph/limits', (route) => route.fulfill({ json: { maxDepth: MAX_DEPTH, maxNodes: 200, maxEdges: 400 } }));
  await page.route((url) => url.pathname === '/api/graph/nodes', (route) => route.fulfill({ json: [orderPlaced] }));
  await page.route(`**/api/graph/nodes/${ORDER_PLACED_ID}/impact*`, (route) => {
    const params = new URL(route.request().url()).searchParams;
    impactRequests.push(params);
    return route.fulfill({ json: impact(params.get('direction') ?? 'upstream', Number(params.get('depth') ?? 2)) });
  });
  await page.route(`**/api/graph/edges/${EDGE_ID}/evidence`, (route) =>
    route.fulfill({ json: { edge: edges[0], snippet: 'await bus.PublishAsync(new OrderPlaced(order.Id));', stale: true } }),
  );
  await page.route('**/api/chat/stream', (route) =>
    route.fulfill({
      status: 200,
      contentType: 'text/event-stream',
      body: sseBody([
        {
          type: 'delta',
          data: { type: 'delta', content: 'OrderPlaced is published by order-service and consumed by billing-service [1].', conversationId: CONVERSATION_ID },
        },
        {
          type: 'citation',
          data: {
            type: 'citation',
            conversationId: CONVERSATION_ID,
            citation: {
              chunkId: 'api-1',
              documentId: 'c0000000-0000-0000-0000-000000000009',
              title: 'Order events',
              quoteSnippet: 'OrderPlaced',
              indexProfile: 'api_specs',
              graphSeedNodeId: ORDER_PLACED_ID,
              api: {
                contractId: 'c0000000-0000-0000-0000-000000000009',
                relativePath: 'contracts/order-events.yaml',
                commitSha: COMMIT_SHA,
                operationIdentifier: 'OrderPlaced',
                operationKind: 'MessageSchema',
                methodOrDirection: null,
                pathOrTopic: 'orders.placed',
                citation: `order-service/contracts/order-events.yaml#OrderPlaced@${COMMIT_SHA}`,
              },
            },
          },
        },
        { type: 'done', data: { type: 'done', conversationId: CONVERSATION_ID } },
      ]),
    }),
  );

  await page.goto('/');
  await signInWithMockOidc(page, 'eng-e2e');

  await page.getByLabel('Message').fill('Which services are affected if the OrderPlaced schema changes?');
  await page.getByRole('button', { name: 'Send' }).click();
  await expect(page.locator('.api-citation-chip')).toHaveText(/\[1\]/);
  await page.getByRole('link', { name: '[1] Open in Impact Explorer' }).click();
  await expect(page).toHaveURL(new RegExp(`/impact/${ORDER_PLACED_ID}$`));
  await expect(page.getByTestId('impact-nodes')).toContainText('notification-worker');

  await page.getByRole('link', { name: 'Impact Explorer', exact: true }).click();
  await expect(page).toHaveURL(/\/impact$/);
  await expect(page.getByTestId('impact-framing')).toHaveText(
    'Showing potentially affected services within the indexed snapshot visible to you.',
  );
  await expect(page.locator('body')).not.toContainText(/exact breakage|will break/i);

  await page.getByLabel('Search graph nodes').fill('OrderPlaced');
  await page.getByRole('button', { name: 'Search', exact: true }).click();
  await page.locator(`.node-result[data-node-id="${ORDER_PLACED_ID}"]`).click();
  await expect(page).toHaveURL(new RegExp(`/impact/${ORDER_PLACED_ID}$`));

  const slider = page.getByTestId('depth-slider');
  await expect(slider).toHaveAttribute('max', String(MAX_DEPTH));
  await expect(page.getByTestId('direction-upstream')).toHaveAttribute('aria-pressed', 'true');
  await expect(page.getByTestId('depth-value')).toHaveText('2');

  const nodes = page.getByTestId('impact-nodes');
  for (const name of ['order-service', 'billing-service', 'notification-worker']) {
    await expect(nodes).toContainText(name);
  }
  await expect(page.getByTestId('applied-depth')).toContainText('Applied depth: 2');
  await expect(page.locator('.graph-canvas canvas').first()).toBeAttached();
  await expect(page.getByTestId('truncation-banner')).toHaveCount(0);
  const lastRequest = impactRequests[impactRequests.length - 1];
  expect(lastRequest.get('direction')).toBe('upstream');
  expect(lastRequest.get('depth')).toBe('2');

  await slider.fill(String(MAX_DEPTH));
  await expect(page.getByTestId('truncation-banner')).toContainText('Results are truncated by workload bounds: the node limit was reached.');

  const graph = page.locator('.graph-canvas');
  await expect(graph.locator('canvas').first()).toBeVisible();
  await page.setViewportSize({ width: 390, height: 780 });
  // A resized canvas can be visible while its entire graph is still offscreen.
  await expect.poll(() => graph.evaluate(container =>
    Array.from(container.querySelectorAll('canvas')).some(canvas => {
      if (canvas.clientWidth > container.clientWidth + 1) return false;
      const context = canvas.getContext('2d');
      if (!context) return false;
      const pixels = context.getImageData(0, 0, canvas.width, canvas.height).data;
      return pixels.some((value, i) => i % 4 === 3 && value > 0);
    }),
  )).toBe(true);
  await expect(page.getByTestId('depth-value')).toHaveText(String(MAX_DEPTH));
  await page.getByRole('button', { name: 'View evidence: order-service → OrderPlaced' }).click();
  const drawer = page.getByTestId('evidence-drawer');
  await expect(drawer.getByTestId('evidence-commit')).toHaveText(COMMIT_SHA.slice(0, 7));
  await expect(drawer.getByTestId('evidence-commit')).toHaveAttribute('title', COMMIT_SHA);
  await expect(drawer.getByTestId('evidence-path')).toHaveText('src/Orders/OrderPublisher.cs');
  await expect(drawer.getByTestId('evidence-lines')).toHaveText('L12-L18');
  await expect(drawer.getByTestId('evidence-snippet')).toHaveText('await bus.PublishAsync(new OrderPlaced(order.Id));');
  await expect(drawer.getByTestId('evidence-stale')).toBeVisible();
});
