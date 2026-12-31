import { test, expect } from '@playwright/test';

function sseBody(events: Array<{ type: string; data: Record<string, unknown> }>): string {
  return events.map((e) => `event: ${e.type}\ndata: ${JSON.stringify(e.data)}\n\n`).join('');
}

test('night mode follows the device until a choice is made and survives reload', async ({ page }) => {
  await page.route('**/api/chat/conversations', route => route.fulfill({ json: [] }));
  await page.emulateMedia({ colorScheme: 'dark' });
  await page.goto('/');
  const toggle = page.getByRole('button', { name: 'Night mode' });
  const workspace = page.locator('.chat-shell');
  await expect(toggle).toHaveAttribute('aria-pressed', 'true');
  await expect(workspace).toHaveCSS('color-scheme', 'dark');
  const nightSurface = await workspace.evaluate(el => getComputedStyle(el).backgroundColor);
  await page.emulateMedia({ colorScheme: 'light' });
  await expect(toggle).toHaveAttribute('aria-pressed', 'false');
  await expect(workspace).not.toHaveCSS('background-color', nightSurface);
  await page.setViewportSize({ width: 320, height: 640 });
  await expect(toggle).toBeInViewport();
  await toggle.press('Space');
  await expect(workspace).toHaveCSS('background-color', nightSurface);
  await page.reload();
  await expect(toggle).toHaveAttribute('aria-pressed', 'true');
  await expect(workspace).toHaveCSS('background-color', nightSurface);
  await toggle.click();
  await page.emulateMedia({ colorScheme: 'dark' });
  await expect(workspace).toHaveCSS('color-scheme', 'light');
});

test('US-1, US-2, US-3: cited chat answers and source preview drawer with stubbed backend', async ({ page }) => {
  await page.route('**/api/chat/conversations', async (route) => {
    await route.fulfill({ json: [] });
  });

  await page.route('**/api/knowledge/documents/*/preview', async (route) => {
    const url = route.request().url();
    if (url.includes('doc-cert-1')) {
      await route.fulfill({
        json: {
          id: 'doc-cert-1',
          title: 'Material Certificate CERT-001',
          fileName: 'cert-001.txt',
          contentType: 'text/plain',
          previewKind: 'text',
          textContent: 'Certificate CERT-001\nExpiry Date: 2026-12-10',
          supportsPdfRegionViewer: false,
        },
      });
      return;
    }

    await route.fulfill({
      json: {
        id: 'doc-sp-200',
        title: 'Piping Specification SP-200',
        fileName: 'sp-200.md',
        contentType: 'text/markdown',
        previewKind: 'markdown',
        textContent: '# Clause 4.2 Weld Inspection\n100% radiographic testing (RT) required.',
        supportsPdfRegionViewer: false,
      },
    });
  });

  await page.route('**/api/chat/stream', async (route) => {
    const req = route.request().postDataJSON() as { message: string };
    const msg = req.message.toLowerCase();

    if (msg.includes('1234-me-dwg-001')) {
      await route.fulfill({
        status: 200,
        contentType: 'text/event-stream',
        body: sseBody([
          { type: 'delta', data: { type: 'delta', content: 'Current revision is Rev B; updated nozzle orientation [1].', conversationId: '11111111-1111-1111-1111-111111111111' } },
          {
            type: 'citation',
            data: {
              type: 'citation',
              conversationId: '11111111-1111-1111-1111-111111111111',
              citation: {
                chunkId: 'c1',
                documentId: 'doc-dwg-b',
                title: 'Drawing 1234-ME-DWG-001',
                revision: 'B',
                clause: 'Title Block',
                page: 1,
                quoteSnippet: 'Rev B: Updated nozzle orientation',
              },
            },
          },
          { type: 'done', data: { type: 'done', conversationId: '11111111-1111-1111-1111-111111111111' } },
        ]),
      });
      return;
    }

    if (msg.includes('expire')) {
      await route.fulfill({
        status: 200,
        contentType: 'text/event-stream',
        body: sseBody([
          { type: 'delta', data: { type: 'delta', content: 'Two certificates expire in 30 days: CERT-001 [1] and CERT-002 [2].', conversationId: '11111111-1111-1111-1111-111111111111' } },
          {
            type: 'citation',
            data: {
              type: 'citation',
              conversationId: '11111111-1111-1111-1111-111111111111',
              citation: {
                chunkId: 'c2',
                documentId: 'doc-cert-1',
                title: 'Material Certificate CERT-001',
                docNumber: 'CERT-001',
                revision: '1',
                page: 1,
                quoteSnippet: 'Expiry Date: 2026-12-10',
              },
            },
          },
          {
            type: 'citation',
            data: {
              type: 'citation',
              conversationId: '11111111-1111-1111-1111-111111111111',
              citation: {
                chunkId: 'c3',
                documentId: 'doc-cert-2',
                title: 'Material Certificate CERT-002',
                docNumber: 'CERT-002',
                revision: '1',
                page: 1,
                quoteSnippet: 'Expiry Date: 2026-12-25',
              },
            },
          },
          { type: 'done', data: { type: 'done', conversationId: '11111111-1111-1111-1111-111111111111' } },
        ]),
      });
      return;
    }

    await route.fulfill({
      status: 200,
      contentType: 'text/event-stream',
      body: sseBody([
        { type: 'delta', data: { type: 'delta', content: 'Piping spec requires 100% RT per Clause 4.2 [1].', conversationId: '11111111-1111-1111-1111-111111111111' } },
        {
          type: 'citation',
          data: {
            type: 'citation',
            conversationId: '11111111-1111-1111-1111-111111111111',
            citation: {
              chunkId: 'c4',
              documentId: 'doc-sp-200',
              title: 'Piping Specification SP-200',
              revision: 'C01',
              clause: 'Clause 4.2',
              page: 3,
              quoteSnippet: '100% radiographic testing (RT) required.',
            },
          },
        },
        { type: 'done', data: { type: 'done', conversationId: '11111111-1111-1111-1111-111111111111' } },
      ]),
    });
  });

  await page.goto('/');

  // US-1
  const messages = page.locator('.messages');
  const composer = page.getByLabel('Message');
  await composer.fill('What is the current revision of drawing 1234-ME-DWG-001, and what changed in it?');
  await page.getByRole('button', { name: 'Send' }).click();
  await expect(messages.getByText('Current revision is Rev B')).toBeVisible();

  // US-2
  await page.setViewportSize({ width: 390, height: 780 });
  await composer.fill('Which material certificates expire in the next 30 days?');
  await page.getByRole('button', { name: 'Send' }).click();
  await expect(messages.getByText('Two certificates expire in 30 days')).toBeVisible();
  await page.getByRole('button', { name: /Material Certificate CERT-001/ }).first().click();
  await expect(page.getByRole('dialog')).toContainText('Expiry Date: 2026-12-10');
  await expect(page.getByRole('dialog')).toHaveCSS('width', '390px');
  await page.getByRole('button', { name: 'Menu', exact: true }).evaluate((button) => button.focus());
  await expect(page.locator('[role="dialog"] .close-btn')).toBeFocused();
  await page.getByRole('button', { name: 'Close preview' }).click();
  await expect(page.getByRole('button', { name: /Material Certificate CERT-001/ }).first()).toBeFocused();

  // US-3 + R3 keyboard focus trap & Escape focus restoration
  await page.setViewportSize({ width: 1280, height: 720 });
  await composer.fill('What does the piping specification require for weld inspection?');
  await page.getByRole('button', { name: 'Send' }).click();
  await expect(messages.getByText('Piping spec requires 100% RT per Clause 4.2')).toBeVisible();
  const spChip = page.getByRole('button', { name: /Piping Specification SP-200/ }).first();
  await spChip.focus();
  await page.keyboard.press('Enter');
  await expect(page.getByRole('dialog')).toContainText('100% radiographic testing (RT) required.');
  await page.keyboard.press('Tab');
  await page.keyboard.press('Shift+Tab');
  await expect(page.locator('[role="dialog"] .close-btn')).toBeFocused();
  await page.keyboard.press('Escape');
  await expect(page.getByRole('dialog')).toHaveCount(0);
  await expect(spChip).toBeFocused();
});

test('phone: deleting the open conversation from History returns focus to the toggle', async ({ page }) => {
  await page.setViewportSize({ width: 320, height: 640 });
  const id = '33333333-3333-3333-3333-333333333333';
  let conversations = [{ id, title: 'Pump review' }];
  await page.route('**/api/chat/conversations', route => route.fulfill({ json: conversations }));
  await page.route(`**/api/chat/conversations/${id}`, route => {
    if (route.request().method() !== 'DELETE') {
      return route.fulfill({ json: { id, title: 'Pump review', messages: [] } });
    }
    conversations = [];
    return route.fulfill({ status: 204 });
  });
  await page.goto('/');
  const history = page.getByRole('button', { name: 'History' });
  await history.click();
  await page.getByRole('button', { name: 'Pump review', exact: true }).press('Enter');
  await expect(history).toBeFocused();
  await history.click();
  await page.getByRole('button', { name: 'Delete Pump review' }).press('Enter');
  await expect(history).toBeFocused();
});

test('phone: edit a starter question, retain filters and draft across history, then send', async ({ page }) => {
  await page.setViewportSize({ width: 320, height: 640 });
  await page.route('**/api/chat/conversations', route => route.fulfill({ json: [] }));
  await page.route('**/api/chat/stream', route => route.fulfill({
    contentType: 'text/event-stream',
    body: sseBody([
      { type: 'delta', data: { type: 'delta', content: 'Revision B' } },
      { type: 'done', data: { type: 'done' } },
    ]),
  }));
  await page.goto('/');
  const composer = page.getByLabel('Message', { exact: true });
  await page.getByRole('button', { name: 'History' }).click();
  await page.getByRole('button', { name: 'New chat' }).press('Enter');
  await expect(page.getByRole('button', { name: 'History' })).toBeFocused();
  await page.getByRole('button', { name: /What changed in drawing/ }).click();
  await expect(composer).toBeFocused();
  await expect(composer).toHaveValue(/1234-ME-DWG-001/);
  await composer.fill('Check the drawing');
  await page.getByTestId('chat-scope-docs').click();
  await page.getByRole('button', { name: 'Filters' }).click();
  await page.getByLabel('Document type').selectOption('Drawing');
  await page.getByRole('button', { name: 'Filters (1)' }).click();
  await page.getByRole('button', { name: 'History' }).click();
  await expect(page.getByRole('button', { name: 'New chat' })).toBeVisible();
  await page.getByRole('button', { name: 'Back to chat' }).click();
  await expect(composer).toHaveValue('Check the drawing');
  await expect(page.getByRole('button', { name: 'Send', exact: true })).toBeInViewport();
  const request = page.waitForRequest('**/api/chat/stream');
  await composer.press('Enter');
  expect((await request).postDataJSON()).toMatchObject({
    message: 'Check the drawing', scopes: ['docs'], documentType: 'Drawing',
  });
  await expect(page.locator('.message.assistant')).toContainText('Revision B');
  for (const width of [320, 390, 768, 1024, 1440]) {
    await page.setViewportSize({ width, height: 640 });
    const overflow = await page.locator('html, .shell-main, .messages').evaluateAll(
      elements => elements.filter(el => el.scrollWidth > el.clientWidth + 1).map(el => el.className),
    );
    expect(overflow, `horizontal overflow at ${width}px`).toEqual([]);
  }
});
