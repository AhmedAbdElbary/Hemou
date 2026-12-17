import { describe, expect, it } from 'vitest';
import { environment as prodEnv } from './environment.production';
import { environment as devEnv } from './environment.development';

describe('OIDC environment scopes', () => {
  const requiredWriteScopes = ['workorders:write', 'changerequests:write'];

  it.each([
    ['production', prodEnv.oidc.scope],
    ['development', devEnv.oidc.scope],
  ])('%s environment requests optional write scopes matching backend write tools', (_, scopeStr) => {
    const scopes = scopeStr.split(/\s+/);
    for (const required of requiredWriteScopes) {
      expect(scopes).toContain(required);
    }
  });

  it('production environment does not hardcode a localhost OIDC authority', () => {
    expect(prodEnv.oidc.authority).toBe('');
    expect(prodEnv.oidc.authority).not.toMatch(/localhost|127\.0\.0\.1/i);
    expect(devEnv.oidc.authority).toBe('http://localhost:8180/realms/hemou');
  });
});
