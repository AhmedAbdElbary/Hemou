import { test, expect } from '@playwright/test';

// US-4 smoke test: "Show all drawings for pump skid P-101"
test('US-4: filters document library by Drawing type and pump skid P-101', async ({ page }) => {
  await page.goto('http://localhost:4200/library');

  await page.getByLabel('Filter by document type').selectOption('Drawing');
  await page.getByLabel('Filter by metadata key').fill('equipment_tag');
  await page.getByLabel('Filter by metadata value').fill('P-101');
  await page.getByLabel('Filter by metadata value').press('Enter');

  await expect(page.locator('table tbody tr').first()).toBeVisible();
  const rows = page.locator('table tbody tr');
  const count = await rows.count();
  expect(count).toBeGreaterThan(0);

  for (let i = 0; i < count; i++) {
    await expect(rows.nth(i)).toContainText('Drawing');
  }
});
