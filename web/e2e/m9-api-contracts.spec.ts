import { expect, test } from '@playwright/test';
import { setupMockOidc, signInWithMockOidc } from './oidc-auth.fixture';

const CONTRACT_ID = 'c0000000-0000-0000-0000-000000000001';
const CONVERSATION_ID = '22222222-2222-2222-2222-222222222222';

function sseBody(events: Array<{ type: string; data: Record<string, unknown> }>): string {
  return events.map((e) => `event: ${e.type}\ndata: ${JSON.stringify(e.data)}\n\n`).join('');
}

const summary = {
  id: CONTRACT_ID,
  repositoryId: '11111111-1111-1111-1111-111111111111',
  sourceName: 'order-service',
  relativePath: 'contracts/order-api.yaml',
  contractKind: 'OpenApi',
  specVersion: '3.1.0',
  title: 'Order API',
  version: '1.0.0',
  commitSha: 'a1b2c3d4e5f6',
  operationCount: 2,
  updatedAtUtc: '2026-12-01T10:00:00Z',
};

const detail = {
  ...summary,
  fileHash: 'sha256:abc',
  dependencyFingerprint: 'sha256:def',
  securitySchemes: [
    { name: 'bearerAuth', type: 'Http', rawType: 'http', in: null, parameterName: null, scheme: 'bearer', bearerFormat: 'JWT', openIdConnectUrl: null, scopes: [] },
  ],
  operations: [
    {
      id: 'op-1',
      identifier: 'createOrder',
      operationKind: 'HttpEndpoint',
      methodOrDirection: 'POST',
      pathOrTopic: '/api/v1/orders',
      summary: 'Create an order',
      requestSchema: { type: 'object', required: ['order_id', 'customer_id'], properties: { order_id: { type: 'string', pattern: '^[A-Z0-9]'.repeat(40) } } },
      responseSchema: { type: 'object' },
      effectiveAuth: { kind: 'requirements', alternatives: [[{ scheme: 'bearerAuth', scopes: [] }]] },
    },
    {
      id: 'op-2',
      identifier: 'getOrder',
      operationKind: 'HttpEndpoint',
      methodOrDirection: 'GET',
      pathOrTopic: '/api/v1/orders/{id}',
      summary: null,
      requestSchema: null,
      responseSchema: null,
      effectiveAuth: { kind: 'unknown' },
    },
  ],
};

test('M9: Engineer browses API contracts and follows a routed API citation from chat', async ({ page }) => {
  await setupMockOidc(page, ['Engineer', 'Reader'], 'eng-e2e');
  let chatRequest: Record<string, unknown> | undefined;

  await page.route('**/api/chat/conversations', (route) => route.fulfill({ json: [] }));
  await page.route((url) => url.pathname === '/api/contracts', (route) =>
    route.fulfill({ json: { items: [summary], totalCount: 1, page: 1, pageSize: 20 } }),
  );
  await page.route(`**/api/contracts/${CONTRACT_ID}`, (route) => route.fulfill({ json: detail }));
  await page.route('**/api/chat/stream', async (route) => {
    chatRequest = route.request().postDataJSON() as Record<string, unknown>;
    await route.fulfill({
      status: 200,
      contentType: 'text/event-stream',
      body: sseBody([
        {
          type: 'delta',
          data: { type: 'delta', content: 'POST /api/v1/orders expects an order_id payload [1], validated by OrderValidator [2].', conversationId: CONVERSATION_ID },
        },
        {
          type: 'citation',
          data: {
            type: 'citation',
            conversationId: CONVERSATION_ID,
            citation: {
              chunkId: 'api-1',
              documentId: CONTRACT_ID,
              title: 'Order API',
              quoteSnippet: 'POST /api/v1/orders',
              indexProfile: 'api_specs',
              api: {
                contractId: CONTRACT_ID,
                relativePath: 'contracts/order-api.yaml',
                commitSha: 'a1b2c3d4e5f6',
                operationIdentifier: 'createOrder',
                operationKind: 'HttpEndpoint',
                methodOrDirection: 'POST',
                pathOrTopic: '/api/v1/orders',
                citation: 'order-service/contracts/order-api.yaml#createOrder@a1b2c3d4e5f6',
              },
            },
          },
        },
        {
          type: 'citation',
          data: {
            type: 'citation',
            conversationId: CONVERSATION_ID,
            citation: {
              chunkId: 'code-1',
              documentId: 'cu-1',
              title: 'OrderValidator.cs',
              quoteSnippet: 'public ValidationResult Validate(Order order)',
              indexProfile: 'code',
              code: {
                repositoryName: 'order-service',
                relativePath: 'src/Orders/OrderValidator.cs',
                commitSha: 'a1b2c3d4e5f6',
                startLine: 2,
                endLine: 3,
                symbolName: 'Validate',
                citation: 'order-service/src/Orders/OrderValidator.cs:L2-L3@a1b2c3d4e5f6',
              },
            },
          },
        },
        { type: 'done', data: { type: 'done', conversationId: CONVERSATION_ID } },
      ]),
    });
  });

  await page.goto('/');
  await signInWithMockOidc(page, 'eng-e2e');

  await page.getByRole('link', { name: 'API Contracts' }).click();
  await expect(page).toHaveURL(/\/contracts$/);
  await page.locator('.contract-item', { hasText: 'Order API' }).click();
  await expect(page).toHaveURL(new RegExp(`/contracts/${CONTRACT_ID}$`));

  const create = page.locator('[data-operation="createOrder"]');
  await expect(create.locator('.method-badge')).toHaveText('POST');
  await expect(create.locator('.operation-path')).toHaveText('/api/v1/orders');
  await expect(create.locator('[data-testid="effective-auth"]')).toContainText('bearerAuth');
  await expect(page.locator('[data-operation="getOrder"] [data-testid="effective-auth"]')).toContainText('Unknown (not declared)');

  await create.locator('[data-testid="request-schema"] summary').click();
  expect(await page.locator('.shell-main').evaluate(el => el.scrollWidth <= el.clientWidth)).toBe(true);

  await page.getByRole('link', { name: 'Chat' }).click();
  await expect(page.getByTestId('chat-scope-auto')).toHaveAttribute('aria-pressed', 'true');
  await page.getByLabel('Message').fill('What payload does POST /api/v1/orders expect and which C# handler validates it?');
  await page.getByRole('button', { name: 'Send' }).click();

  await expect(page.locator('.messages').getByText('validated by OrderValidator')).toBeVisible();
  expect(chatRequest?.['scopes']).toEqual(['auto']);
  expect(chatRequest).not.toHaveProperty('mode');

  const apiChip = page.locator('.api-citation-chip');
  await expect(apiChip.getByTestId('profile-badge')).toHaveText('API Specs');
  await expect(page.locator('.code-citation-chip').getByTestId('profile-badge')).toHaveText('Code');
  await expect(apiChip).toHaveText(/^\s*API Specs\[1\] POST \/api\/v1\/orders/);
  await expect(page.locator('.code-citation-chip')).toHaveText(/^\s*Code\[2\] order-service/);

  await apiChip.click();
  await expect(page).toHaveURL(new RegExp(`/contracts/${CONTRACT_ID}$`));
  await expect(page.locator('[data-operation="createOrder"] .operation-path')).toHaveText('/api/v1/orders');
});
