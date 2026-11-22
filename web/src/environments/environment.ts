export const environment = {
  // Same origin: the API is served behind the same reverse proxy as the app.
  apiBaseUrl: '',
  jobsPollIntervalMs: 3000,
  oidc: {
    authority: 'http://localhost:8180/realms/hemou',
    clientId: 'hemou-web',
    scope: 'openid profile email roles groups assets:read workorders:read changerequests:read workorders:write changerequests:write',
  },
};