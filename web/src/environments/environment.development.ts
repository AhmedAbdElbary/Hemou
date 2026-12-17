export const environment = {
  apiBaseUrl: 'http://localhost:5000',
  jobsPollIntervalMs: 3000,
  demoMode: false,
  oidc: {
    authority: 'http://localhost:8180/realms/hemou',
    clientId: 'hemou-web',
    scope: 'openid profile email roles groups assets:read workorders:read changerequests:read workorders:write changerequests:write',
  },
};