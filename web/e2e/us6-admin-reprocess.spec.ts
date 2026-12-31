import { expect, test } from '@playwright/test';
import { setupMockOidc, signInWithMockOidc } from './oidc-auth.fixture';

test('US-6: Admin adds a new format and document type via config and triggers reprocess', async ({ page }) => {
  await setupMockOidc(page, ['Admin', 'Reader'], 'admin-us6');

  let formatSaved = false;
  let docTypeSaved = false;
  let reprocessTriggered = false;

  await page.route('**/api/chat/conversations', (route) =>
    route.fulfill({ status: 200, contentType: 'application/json', body: '[]' }),
  );
  await page.route('**/api/admin/sources', (route) =>
    route.fulfill({ status: 200, contentType: 'application/json', body: '[]' }),
  );
  await page.route('**/api/admin/formats', (route) =>
    route.fulfill({ status: 200, contentType: 'application/json', body: '[]' }),
  );
  await page.route('**/api/admin/formats/*', (route) => {
    formatSaved = true;
    return route.fulfill({
      status: 200,
      contentType: 'application/json',
      body: JSON.stringify({
        name: 'dxf',
        extensions: ['.dxf'],
        mimeTypes: ['application/dxf'],
        enabled: true,
        maxBytes: 20971520,
        parserName: 'PlainText',
      }),
    });
  });
  await page.route('**/api/admin/document-types', (route) =>
    route.fulfill({ status: 200, contentType: 'application/json', body: '[]' }),
  );
  await page.route('**/api/admin/document-types/*', (route) => {
    docTypeSaved = true;
    return route.fulfill({
      status: 200,
      contentType: 'application/json',
      body: JSON.stringify({
        name: 'PipingIsometric',
        description: 'Isometric piping drawing',
        classifierRules: [{ pattern: 'ISO-PIPING', weight: 1.0 }],
        fields: [{ name: 'line_number', dataType: 'String', required: true, validationRegex: '^[A-Z0-9-]+$', isPersonalData: false }],
      }),
    });
  });
  await page.route('**/api/admin/templates', (route) =>
    route.fulfill({ status: 200, contentType: 'application/json', body: '[]' }),
  );
  await page.route('**/api/admin/reprocess', (route) => {
    reprocessTriggered = true;
    return route.fulfill({
      status: 202,
      contentType: 'application/json',
      body: JSON.stringify({ queuedJobIds: ['00000000-0000-0000-0000-000000000002'] }),
    });
  });

  await signInWithMockOidc(page, 'admin-us6');
  await page.getByRole('button', { name: 'More', exact: true }).click();
  await page.getByRole('link', { name: 'Admin' }).click();
  await expect(page).toHaveURL(/\/admin$/);

  await page.getByTestId('tab-formats-types').click();

  await page.getByTestId('format-name-input').fill('dxf');
  await page.getByTestId('format-extensions-input').fill('.dxf');
  await page.getByTestId('format-mimes-input').fill('application/dxf');
  await page.getByTestId('format-parser-input').fill('PlainText');
  await page.getByTestId('format-save-btn').click();
  await expect.poll(() => formatSaved).toBe(true);
  await expect(page.getByTestId('formats-table')).toContainText('.dxf');

  await page.getByTestId('doctype-name-input').fill('PipingIsometric');
  await page.getByTestId('doctype-desc-input').fill('Isometric piping drawing');
  await page.getByTestId('doctype-rule-pattern-input').fill('ISO-PIPING');
  await page.getByTestId('doctype-field-name-input').fill('line_number');
  await page.getByTestId('doctype-save-btn').click();
  await expect.poll(() => docTypeSaved).toBe(true);
  await expect(page.getByTestId('doctypes-table')).toContainText('PipingIsometric');

  await page.getByTestId('reprocess-trigger-btn').click();
  await expect.poll(() => reprocessTriggered).toBe(true);
  await expect(page.getByTestId('reprocess-status')).toContainText('Queued 1 reprocess job(s)');
});

test('US-6: Non-Admin user is forbidden from /admin', async ({ page }) => {
  await setupMockOidc(page, ['Reader'], 'reader-us6');

  await page.route('**/api/chat/conversations', (route) =>
    route.fulfill({ status: 200, contentType: 'application/json', body: '[]' }),
  );
  await page.route('**/api/admin/**', (route) =>
    route.fulfill({
      status: 403,
      contentType: 'application/problem+json',
      body: JSON.stringify({ title: 'Forbidden', status: 403 }),
    }),
  );

  await signInWithMockOidc(page, 'reader-us6');
  await page.getByRole('button', { name: 'More', exact: true }).click();
  await expect(page.getByRole('link', { name: 'Privacy' })).toBeVisible();
  await expect(page.getByRole('link', { name: 'Admin' })).toHaveCount(0);

  await page.goto('/admin');
  await expect(page).not.toHaveURL(/\/admin$/);
});
