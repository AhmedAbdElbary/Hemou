export const environment = {
  // Same origin: the API is served behind the same reverse proxy as the app.
  apiBaseUrl: '',
  jobsPollIntervalMs: 3000,
  demoMode: false,
  oidc: {
    // Loaded at runtime from /api/identity/oidc-config; never hardcode loopback in production.
    authority: '',
    clientId: 'hemou-web',
    scope: 'openid profile email roles groups assets:read workorders:read changerequests:read workorders:write changerequests:write',
  },
};
