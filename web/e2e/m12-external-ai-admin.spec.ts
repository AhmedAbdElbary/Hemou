import { expect, test } from '@playwright/test';
import { setupMockOidc, signInWithMockOidc } from './oidc-auth.fixture';

test('M12: Admin manages external AI provider, tests connection, binds profile, and configures source egress', async ({ page }) => {
  await setupMockOidc(page, ['Admin', 'Reader'], 'admin-m12');

  let testedConnection = false;
  let boundProviders = false;
  let updatedEgress = false;

  await page.route('**/api/chat/conversations', (route) =>
    route.fulfill({ status: 200, contentType: 'application/json', body: '[]' }),
  );

  await page.route('**/api/admin/sources', (route) =>
    route.fulfill({
      status: 200,
      contentType: 'application/json',
      body: JSON.stringify([
        {
          name: 'docs-dev',
          kind: 'Document',
          rootPath: './samples/docs',
          indexProfile: 'docs',
          allowedPrincipals: ['group:engineering'],
          enabled: true,
          updatedAtUtc: '2026-12-02T10:00:00Z',
          allowExternalAiEgress: false,
          dataClassification: 'Internal',
          piiRedactionBeforeExternal: true,
        },
      ]),
    }),
  );

  await page.route('**/api/admin/sources/docs-dev/external-egress', (route) => {
    updatedEgress = true;
    return route.fulfill({
      status: 200,
      contentType: 'application/json',
      body: JSON.stringify({
        name: 'docs-dev',
        kind: 'Document',
        rootPath: './samples/docs',
        indexProfile: 'docs',
        allowedPrincipals: ['group:engineering'],
        enabled: true,
        updatedAtUtc: '2026-12-02T10:05:00Z',
        allowExternalAiEgress: true,
        dataClassification: 'Public',
        piiRedactionBeforeExternal: true,
      }),
    });
  });

  await page.route('**/api/admin/index-profiles', (route) =>
    route.fulfill({
      status: 200,
      contentType: 'application/json',
      body: JSON.stringify([
        {
          name: 'docs',
          embeddingModel: 'qwen3-embedding:0.6b',
          embeddingDimensions: 1024,
          fullTextConfig: 'english',
          targetTokens: 400,
          maxTokens: 600,
          overlapTokens: 50,
          embeddingProviderId: null,
          extractionProviderId: null,
          ocrProviderId: null,
        },
      ]),
    }),
  );

  await page.route('**/api/admin/index-profiles/docs/providers', (route) => {
    boundProviders = true;
    return route.fulfill({
      status: 200,
      contentType: 'application/json',
      body: JSON.stringify({
        name: 'docs',
        embeddingModel: 'qwen3-embedding:0.6b',
        embeddingDimensions: 1024,
        fullTextConfig: 'english',
        targetTokens: 400,
        maxTokens: 600,
        overlapTokens: 50,
        embeddingProviderId: 'ext-emb',
        extractionProviderId: null,
        ocrProviderId: null,
      }),
    });
  });

  await page.route('**/api/admin/ai-providers', (route) =>
    route.fulfill({
      status: 200,
      contentType: 'application/json',
      body: JSON.stringify([
        {
          id: 'ext-emb',
          role: 'Embedding',
          provider: 'OpenAICompatible',
          endpoint: 'https://api.example.com',
          model: 'text-embedding-3-small',
          secretRef: 'env:EXT_KEY',
          hasSecret: true,
          isActive: true,
          supportsEmbeddings: true,
          supportsExtraction: false,
          supportsOcr: false,
          authScheme: 'bearer',
          isExternal: true,
          embeddingDimensions: 1024,
        },
      ]),
    }),
  );

  await page.route('**/api/admin/ai-providers/ext-emb/test-connection', (route) => {
    testedConnection = true;
    return route.fulfill({
      status: 200,
      contentType: 'application/json',
      body: JSON.stringify({
        status: 'ok',
        latencyMs: 37,
        model: 'text-embedding-3-small',
        dimensions: 1024,
      }),
    });
  });

  await signInWithMockOidc(page, 'admin-m12');
  await page.getByRole('button', { name: 'More', exact: true }).click();
  await page.getByRole('link', { name: 'Admin' }).click();
  await expect(page).toHaveURL(/\/admin$/);

  // 1. Sources: Confidential disables toggle; Public enables & saves egress
  await page.getByTestId('source-edit-btn').first().click();
  await page.getByTestId('source-classification-select').selectOption('Confidential');
  await expect(page.getByTestId('source-egress-toggle')).toBeDisabled();
  await page.getByTestId('source-classification-select').selectOption('Public');
  await expect(page.getByTestId('source-egress-toggle')).toBeEnabled();
  await page.getByTestId('source-egress-toggle').check();
  await page.getByTestId('source-save-egress-btn').click();
  await expect.poll(() => updatedEgress).toBe(true);

  // 2. Profiles & Providers: test connection & bind embedding provider
  await page.getByTestId('tab-profiles-providers').click();
  await expect(page.getByTestId('provider-badges-ext-emb')).toContainText('Embeddings');
  await page.getByTestId('provider-test-btn-ext-emb').click();
  await expect.poll(() => testedConnection).toBe(true);
  await expect(page.getByTestId('provider-test-result-ext-emb')).toContainText('ok (37ms)');

  await page.getByTestId('profiles-table').getByRole('button', { name: 'Edit' }).first().click();
  await page.getByTestId('profile-embedding-provider-select').selectOption('ext-emb');
  await expect(page.getByTestId('profile-embedding-warning')).toContainText('dimensions must match 1024');
  await page.getByTestId('profile-bind-providers-btn').click();
  await expect.poll(() => boundProviders).toBe(true);
});
