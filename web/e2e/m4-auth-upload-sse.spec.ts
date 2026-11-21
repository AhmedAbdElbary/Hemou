import { createSign, generateKeyPairSync } from 'node:crypto';
import { expect, test } from '@playwright/test';

// Uses mocked OIDC endpoints (discovery, auth redirect, RS256 JWKS/token exchange) and API route interception.
test('M4: authenticated OIDC login, upload smoke, and SSE Bearer header', async ({ page }) => {
  const { privateKey, publicKey } = generateKeyPairSync('rsa', { modulusLength: 2048 });
  const publicJwk = publicKey.export({ format: 'jwk' });
  const signJwt = (payload: Record<string, unknown>) => {
    const header = Buffer.from(JSON.stringify({ alg: 'RS256', typ: 'JWT', kid: 'e2e-k1' })).toString('base64url');
    const body = Buffer.from(JSON.stringify(payload)).toString('base64url');
    const signer = createSign('RSA-SHA256');
    signer.update(`${header}.${body}`);
    const sig = signer.sign(privateKey).toString('base64url');
    return `${header}.${body}.${sig}`;
  };

  let capturedNonce = '';
  const buildJwt = () =>
    signJwt({
      sub: 'e2e-docctrl-1',
      preferred_username: 'doccontrol',
      iss: 'http://localhost:8180/realms/hemou',
      aud: 'hemou-web',
      nonce: capturedNonce,
      realm_access: { roles: ['DocumentController', 'Reader'] },
      iat: Math.floor(Date.now() / 1000) - 5,
      exp: Math.floor(Date.now() / 1000) + 3600,
    });

  await page.route('**/realms/hemou/.well-known/openid-configuration', async (route) => {
    await route.fulfill({
      status: 200,
      contentType: 'application/json',
      body: JSON.stringify({
        issuer: 'http://localhost:8180/realms/hemou',
        authorization_endpoint: 'http://localhost:8180/realms/hemou/protocol/openid-connect/auth',
        token_endpoint: 'http://localhost:8180/realms/hemou/protocol/openid-connect/token',
        userinfo_endpoint: 'http://localhost:8180/realms/hemou/protocol/openid-connect/userinfo',
        jwks_uri: 'http://localhost:8180/realms/hemou/protocol/openid-connect/certs',
      }),
    });
  });

  await page.route('**/realms/hemou/protocol/openid-connect/auth*', async (route) => {
    const reqUrl = new URL(route.request().url());
    const state = reqUrl.searchParams.get('state') ?? '';
    capturedNonce = reqUrl.searchParams.get('nonce') ?? '';
    const redirectUri = reqUrl.searchParams.get('redirect_uri') ?? 'http://localhost:4201/';
    await route.fulfill({
      status: 302,
      headers: {
        Location: `${redirectUri}?code=mock-auth-code&state=${encodeURIComponent(state)}`,
      },
    });
  });

  await page.route('**/realms/hemou/protocol/openid-connect/token', async (route) => {
    const token = buildJwt();
    await route.fulfill({
      status: 200,
      contentType: 'application/json',
      body: JSON.stringify({
        access_token: token,
        id_token: token,
        refresh_token: 'mock-refresh-token',
        token_type: 'Bearer',
        expires_in: 3600,
      }),
    });
  });

  await page.route('**/realms/hemou/protocol/openid-connect/certs', async (route) => {
    await route.fulfill({
      status: 200,
      contentType: 'application/json',
      body: JSON.stringify({ keys: [{ ...publicJwk, kid: 'e2e-k1', use: 'sig', alg: 'RS256' }] }),
    });
  });

  await page.route('**/realms/hemou/protocol/openid-connect/userinfo', async (route) => {
    await route.fulfill({
      status: 200,
      contentType: 'application/json',
      body: JSON.stringify({ sub: 'e2e-docctrl-1', preferred_username: 'doccontrol' }),
    });
  });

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

  await page.goto('/');
  await page.locator('button.auth-btn').click();
  await expect(page.locator('.user-badge')).toContainText('doccontrol');

  // Upload smoke via Library
  await page.locator('nav a[href="/library"]').click();
  await expect(page.locator('app-document-upload')).toBeVisible();
  await page.locator('app-document-upload input[type="file"]').setInputFiles({
    name: 'spec.md',
    mimeType: 'text/markdown',
    buffer: Buffer.from('# Pump P-101\nSpec body.'),
  });
  await expect(page.locator('.upload-feedback')).toContainText('markdown');
  expect(uploadAuthHeader).toMatch(/^Bearer /);

  // Chat SSE Bearer header assertion
  await page.locator('nav a[href="/"]').click();
  await page.locator('.composer textarea').fill('Check pump P-101');
  await page.locator('.composer button.send').click();

  await expect(page.locator('.message.assistant')).toContainText('Pump P-101 is running.');
  await expect(page.locator('app-tool-call-badge')).toContainText('get_asset_details');
  expect(sseAuthHeader).toMatch(/^Bearer /);
});
