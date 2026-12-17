import { createSign, generateKeyPairSync } from 'node:crypto';
import { Page } from '@playwright/test';

export async function setupMockOidc(
  page: Page,
  roles: string[] = ['DocumentController', 'Reader'],
  username = 'doccontrol',
): Promise<string> {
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
  let latestToken = '';
  const buildJwt = () => {
    latestToken = signJwt({
      sub: `e2e-${username}`,
      preferred_username: username,
      iss: 'http://localhost:8180/realms/hemou',
      aud: 'hemou-web',
      nonce: capturedNonce,
      realm_access: { roles },
      iat: Math.floor(Date.now() / 1000) - 5,
      exp: Math.floor(Date.now() / 1000) + 3600,
    });
    return latestToken;
  };

  await page.route('**/api/identity/oidc-config', async (route) => {
    await route.fulfill({
      status: 200,
      contentType: 'application/json',
      body: JSON.stringify({
        authority: 'http://localhost:8180/realms/hemou',
        clientId: 'hemou-web',
        scope:
          'openid profile email roles groups assets:read workorders:read changerequests:read workorders:write changerequests:write',
      }),
    });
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
      body: JSON.stringify({ sub: `e2e-${username}`, preferred_username: username }),
    });
  });

  return latestToken;
}

export async function signInWithMockOidc(page: Page, expectedUsername = 'doccontrol'): Promise<void> {
  await page.goto('/');
  await page.locator('button.auth-btn').click();
  await page.locator('.user-badge', { hasText: expectedUsername }).waitFor({ state: 'visible' });
}
