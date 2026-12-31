import { test, expect } from '@playwright/test';
import { setupMockOidc, signInWithMockOidc } from './oidc-auth.fixture';

// US-4 smoke test: "Show all drawings for pump skid P-101"
test('US-4: filters document library by Drawing type and pump skid P-101', async ({ page }) => {
  await setupMockOidc(page, ['Reader'], 'reader');
  await page.route('**/api/chat/conversations', async (route) => {
    await route.fulfill({ status: 200, contentType: 'application/json', body: '[]' });
  });
  const allDocs = [
    {
      id: 'doc-p101-1',
      source: 'docs-dev',
      externalId: '1234-ME-DWG-001-rev-C.pdf',
      title: 'Pump Skid P-101 General Arrangement',
      fileName: '1234-ME-DWG-001-rev-C.pdf',
      extension: '.pdf',
      detectedMimeType: 'application/pdf',
      sizeBytes: 12345,
      level: 'L2Indexed',
      status: 'Indexed',
      documentType: 'Drawing',
      isOutdated: false,
      createdAtUtc: '2026-12-01T00:00:00Z',
      updatedAtUtc: '2026-12-01T01:00:00Z',
    },
    {
      id: 'doc-spec-1',
      source: 'docs-dev',
      externalId: 'sp-200.pdf',
      title: 'Process Piping Specification SP-200',
      fileName: 'sp-200.pdf',
      extension: '.pdf',
      detectedMimeType: 'application/pdf',
      sizeBytes: 23456,
      level: 'L2Indexed',
      status: 'Indexed',
      documentType: 'TechnicalSpecification',
      isOutdated: false,
      createdAtUtc: '2026-12-01T00:00:00Z',
      updatedAtUtc: '2026-12-01T01:00:00Z',
    },
  ];

  await page.route('**/api/knowledge/documents**', async (route) => {
    const url = new URL(route.request().url());
    if (url.pathname.endsWith('/doc-p101-1/preview')) {
      return route.fulfill({ json: { ...allDocs[0], previewKind: 'text', textContent: 'Drawing revision C' } });
    }
    if (url.pathname.endsWith('/doc-p101-1')) {
      return route.fulfill({ json: {
        ...allDocs[0], isCurrentRevision: true, extractedFields: [], revisionHistory: [],
        warnings: [], classificationConfidence: null, contentHash: 'a'.repeat(64),
      } });
    }
    const docType = url.searchParams.get('documentType');
    const metaKey = url.searchParams.get('metadataKey');
    const metaVal = url.searchParams.get('metadataValue');

    const items =
      docType === 'Drawing' && metaKey === 'equipment_tag' && metaVal === 'P-101'
        ? allDocs.filter((d) => d.documentType === 'Drawing')
        : allDocs;

    await route.fulfill({
      status: 200,
      contentType: 'application/json',
      body: JSON.stringify({
        items,
        totalCount: items.length,
        page: 1,
        pageSize: 20,
      }),
    });
  });

  await signInWithMockOidc(page, 'reader');
  await page.locator('nav a[href="/library"]').click();
  await expect(page.locator('table tbody tr')).toHaveCount(2);

  await page.setViewportSize({ width: 390, height: 780 });
  await expect(page.getByLabel('Search documents')).toBeInViewport();
  await expect(page.getByLabel('Filter by document type')).toBeHidden();
  await page.getByRole('button', { name: 'Filters' }).click();
  await page.getByLabel('Filter by document type').selectOption('Drawing');
  await page.getByLabel('Filter by metadata key').fill('equipment_tag');
  await page.getByLabel('Filter by metadata value').fill('P-101');
  await page.getByLabel('Filter by metadata value').press('Tab');
  await page.getByRole('button', { name: 'Filters (3)' }).click();

  await expect(page.locator('table tbody tr')).toHaveCount(1);
  await expect(page.locator('table tbody tr').first()).toContainText('Pump Skid P-101 General Arrangement');
  await expect(page.locator('table tbody tr').first()).toContainText('Drawing');
  await page.getByRole('button', { name: 'Title' }).click();
  await expect(page.getByRole('columnheader', { name: /Title/ })).toHaveAttribute('aria-sort', 'ascending');
  const title = page.getByRole('button', { name: allDocs[0].title });
  await title.press('Enter');
  await expect(title).toHaveAttribute('aria-current', 'true');
  await expect(page.getByRole('heading', { name: allDocs[0].title })).toBeVisible();
  const preview = page.getByRole('button', { name: 'Preview', exact: true });
  await preview.press('Enter');
  await expect(page.getByRole('dialog')).toContainText('Drawing revision C');
  await page.keyboard.press('Escape');
  await expect(preview).toBeFocused();
  expect(await page.locator('.shell-main').evaluate(el => el.scrollWidth <= el.clientWidth)).toBe(true);
});
