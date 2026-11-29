import { expect, test } from '@playwright/test';
import { setupMockOidc, signInWithMockOidc } from './oidc-auth.fixture';

test('M8: Engineer searches symbols in Code Explorer and opens highlighted snapshot preview', async ({ page }) => {
  await setupMockOidc(page, ['Engineer', 'Reader'], 'eng-e2e');

  await page.route('**/api/chat/conversations', (route) =>
    route.fulfill({ status: 200, contentType: 'application/json', body: '[]' }),
  );

  await page.route('**/api/code/repositories', (route) =>
    route.fulfill({
      status: 200,
      contentType: 'application/json',
      body: JSON.stringify([
        {
          id: '11111111-1111-1111-1111-111111111111',
          name: 'order-service',
          remoteUrl: 'https://example.invalid/order-service.git',
          branch: 'main',
          lastSyncedCommitSha: 'a1b2c3d4e5f6',
          updatedAtUtc: '2026-12-01T10:00:00Z',
        },
      ]),
    }),
  );

  await page.route('**/api/code/symbols*', (route) =>
    route.fulfill({
      status: 200,
      contentType: 'application/json',
      body: JSON.stringify([
        {
          id: 'sym-1',
          codeUnitId: 'cu-1',
          repositoryName: 'order-service',
          relativePath: 'src/Orders/OrderValidator.cs',
          kind: 'method',
          fullyQualifiedName: 'OrderService.Orders.OrderValidator.Validate',
          signature: 'public ValidationResult Validate(Order order)',
          docComment: 'Validates order fields.',
          startLine: 2,
          endLine: 3,
          commitSha: 'a1b2c3d4e5f6',
          citation: 'order-service/src/Orders/OrderValidator.cs:L2-L3@a1b2c3d4e5f6',
        },
      ]),
    }),
  );

  await page.route('**/api/code/snapshots/order-service/a1b2c3d4e5f6/src/Orders/OrderValidator.cs', (route) =>
    route.fulfill({
      status: 200,
      contentType: 'application/json',
      body: JSON.stringify({
        repositoryName: 'order-service',
        relativePath: 'src/Orders/OrderValidator.cs',
        commitSha: 'a1b2c3d4e5f6',
        language: 'csharp',
        lineCount: 3,
        content: 'namespace OrderService.Orders;\npublic ValidationResult Validate(Order order)\n{\n}',
        lines: [
          'namespace OrderService.Orders;',
          'public ValidationResult Validate(Order order)',
          '{',
        ],
      }),
    }),
  );

  await page.goto('/');
  await signInWithMockOidc(page, 'eng-e2e');

  await page.getByRole('link', { name: 'Code' }).click();
  await expect(page).toHaveURL(/\/code$/);
  await expect(page.locator('.repo-name', { hasText: 'order-service' })).toBeVisible();

  await page.getByPlaceholder('Search symbols, methods, or classes…').fill('Validate');
  await page.getByRole('button', { name: 'Search' }).click();
  await expect(page.getByText('OrderService.Orders.OrderValidator.Validate')).toBeVisible();

  await page.getByText('OrderService.Orders.OrderValidator.Validate').click();
  await expect(page).toHaveURL(/\/code\/order-service\/a1b2c3d4e5f6\/src\/Orders\/OrderValidator\.cs\?L=2-3$/);
  await expect(page.locator('.code-line.line-highlighted')).toHaveCount(2);
});
