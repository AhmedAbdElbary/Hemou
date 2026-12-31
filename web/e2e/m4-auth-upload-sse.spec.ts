import { expect, test } from '@playwright/test';
import { setupMockOidc, signInWithMockOidc } from './oidc-auth.fixture';

// Uses shared mocked OIDC fixture and API route interception.
test('M4: authenticated OIDC login, upload smoke, and SSE Bearer header', async ({ page }) => {
  await setupMockOidc(page, ['DocumentController', 'Reader'], 'doccontrol');

  await page.route('**/api/chat/conversations', async (route) => {
    await route.fulfill({ status: 200, contentType: 'application/json', body: '[]' });
  });

  await page.route('**/api/knowledge/documents*', async (route) => {
    await route.fulfill({
      status: 200,
      contentType: 'application/json',
      body: JSON.stringify({ items: [], totalCount: 0, page: 1, pageSize: 20 }),
    });
  });

  let uploadAuthHeader = '';
  await page.route('**/api/ingestion/uploads', async (route) => {
    uploadAuthHeader = route.request().headers()['authorization'] ?? '';
    await route.fulfill({
      status: 202,
      contentType: 'application/json',
      body: JSON.stringify({
        jobId: 'job-e2e-1',
        documentId: 'doc-e2e-1',
        fileName: 'spec.md',
        detectedMimeType: 'text/plain',
        declaredExtension: '.md',
        detectedFormat: 'markdown',
        status: 'Completed',
      }),
    });
  });

  let sseAuthHeader = '';
  await page.route('**/api/chat/stream', async (route) => {
    sseAuthHeader = route.request().headers()['authorization'] ?? '';
    await route.fulfill({
      status: 200,
      contentType: 'text/event-stream',
      body:
        'event: tool_call\ndata: {"type":"tool_call","toolCall":{"toolName":"get_asset_details","summary":"Executed","status":"Succeeded"}}\n\n' +
        'event: delta\ndata: {"type":"delta","content":"Pump P-101 is running."}\n\n' +
        'event: done\ndata: {"type":"done"}\n\n',
    });
  });

  await signInWithMockOidc(page, 'doccontrol');

  // Upload smoke via Library
  await page.setViewportSize({ width: 390, height: 780 });
  const menu = page.getByRole('button', { name: 'Menu', exact: true });
  await menu.click();
  await expect(page.getByRole('link', { name: 'Review', exact: true })).toBeVisible();
  await expect(page.getByRole('link', { name: 'Admin', exact: true })).toHaveCount(0);
  await page.keyboard.press('Escape');
  await expect(menu).toBeFocused();
  await expect(menu).toHaveAttribute('aria-expanded', 'false');
  await menu.press('Enter');
  await page.locator('nav a[href="/library"]').click();
  await expect(menu).toHaveAttribute('aria-expanded', 'false');
  await expect(menu).toBeFocused();
  await expect(page.locator('.current-page')).toHaveText('Library');
  await expect(page.locator('app-document-upload')).toBeVisible();
  const fileInput = page.locator('app-document-upload input[type="file"]');
  await page.getByRole('button', { name: 'Refresh' }).focus();
  await page.keyboard.press('Tab');
  await expect(fileInput).toBeFocused();
  const chooser = page.waitForEvent('filechooser');
  await page.keyboard.press('Enter');
  await (await chooser).setFiles({
    name: 'spec.md',
    mimeType: 'text/markdown',
    buffer: Buffer.from('# Pump P-101\nSpec body.'),
  });
  await expect(page.locator('.upload-feedback')).toContainText('markdown');
  expect(uploadAuthHeader).toMatch(/^Bearer /);

  // Chat SSE Bearer header assertion
  await menu.click();
  await page.locator('nav a[href="/"]').click();
  await page.locator('.composer textarea').fill('Check pump P-101');
  await page.locator('.composer button.send').click();

  await expect(page.locator('.message.assistant')).toContainText('Pump P-101 is running.');
  await expect(page.locator('app-tool-call-badge')).toContainText('get_asset_details');
  expect(sseAuthHeader).toMatch(/^Bearer /);
});
