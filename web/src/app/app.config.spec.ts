import { HttpBackend, provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { StsConfigLoader } from 'angular-auth-oidc-client';
import { firstValueFrom } from 'rxjs';
import { environment as activeEnv } from '../environments/environment';
import { environment as devEnv } from '../environments/environment.development';
import { environment as prodEnv } from '../environments/environment.production';
import { appConfig, oidcConfigLoaderFactory } from './app.config';
import { AuthService } from './core/auth/auth.service';

describe('appConfig OIDC runtime loader', () => {
  afterEach(() => {
    TestBed.resetTestingModule();
  });

  it('loads OIDC authority, clientId, and scope from /api/identity/oidc-config', async () => {
    TestBed.configureTestingModule({
      providers: [
        ...appConfig.providers,
        { provide: AuthService, useValue: { initialize: () => Promise.resolve() } },
        provideHttpClientTesting(),
      ],
    });

    const loader = TestBed.inject(StsConfigLoader);
    const httpMock = TestBed.inject(HttpTestingController);

    const configsPromise = firstValueFrom(loader.loadConfigs());
    const req = httpMock.expectOne(`${activeEnv.apiBaseUrl}/api/identity/oidc-config`);
    expect(req.request.method).toBe('GET');
    req.flush({
      authority: 'https://idp.example.com/realms/hemou',
      clientId: 'hemou-web-prod',
      scope: 'openid profile email',
    });

    const configs = await configsPromise;
    expect(configs).toHaveLength(1);
    expect(configs[0].authority).toBe('https://idp.example.com/realms/hemou');
    expect(configs[0].clientId).toBe('hemou-web-prod');
    expect(configs[0].scope).toBe('openid profile email');
    httpMock.verify();
  });

  it('does not fall back to localhost in production when /api/identity/oidc-config fails or returns empty authority', async () => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });

    const httpBackend = TestBed.inject(HttpBackend);
    const httpMock = TestBed.inject(HttpTestingController);
    const loader = oidcConfigLoaderFactory(httpBackend, prodEnv);

    const errorPromise = firstValueFrom(loader.loadConfigs());
    const failedReq = httpMock.expectOne('/api/identity/oidc-config');
    failedReq.flush('unavailable', { status: 503, statusText: 'Service Unavailable' });
    await expect(errorPromise).rejects.toBeTruthy();

    const emptyPromise = firstValueFrom(loader.loadConfigs());
    const emptyReq = httpMock.expectOne('/api/identity/oidc-config');
    emptyReq.flush({ authority: '', clientId: 'hemou-web', scope: 'openid' });
    await expect(emptyPromise).rejects.toThrow('OIDC authority is not configured.');
    httpMock.verify();
  });

  it('falls back to development authority when /api/identity/oidc-config is unavailable in development', async () => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });

    const httpBackend = TestBed.inject(HttpBackend);
    const httpMock = TestBed.inject(HttpTestingController);
    const loader = oidcConfigLoaderFactory(httpBackend, devEnv);

    const configsPromise = firstValueFrom(loader.loadConfigs());
    const req = httpMock.expectOne(`${devEnv.apiBaseUrl}/api/identity/oidc-config`);
    req.error(new ProgressEvent('error'));

    const configs = await configsPromise;
    expect(configs).toHaveLength(1);
    expect(configs[0].authority).toBe('http://localhost:8180/realms/hemou');
    expect(configs[0].clientId).toBe(devEnv.oidc.clientId);
    httpMock.verify();
  });
});
