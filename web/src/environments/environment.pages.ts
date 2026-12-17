export const environment = {
  apiBaseUrl: '',
  jobsPollIntervalMs: 3000,
  demoMode: true,
  oidc: {
    authority: '',
    clientId: 'hemou-web',
    scope: 'openid profile email roles groups assets:read workorders:read changerequests:read workorders:write changerequests:write',
  },
};
