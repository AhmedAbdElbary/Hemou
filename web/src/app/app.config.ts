import { HttpBackend, HttpClient, provideHttpClient, withInterceptors } from '@angular/common/http';
import {
  ApplicationConfig,
  inject,
  provideAppInitializer,
  provideBrowserGlobalErrorListeners,
} from '@angular/core';
import { provideRouter } from '@angular/router';
import {
  LogLevel,
  OpenIdConfiguration,
  provideAuth,
  StsConfigHttpLoader,
  StsConfigLoader,
} from 'angular-auth-oidc-client';
import { catchError, map, of, throwError } from 'rxjs';

import { environment } from '../environments/environment';
import { authInterceptor } from './core/auth/auth.interceptor';
import { AuthService } from './core/auth/auth.service';
import { getDemoInterceptors, getDemoProviders } from './core/demo/demo-runtime';
import { traceparentInterceptor } from './core/observability/traceparent.interceptor';
import { routes } from './app.routes';

export interface RuntimeOidcConfig {
  authority?: string;
  clientId?: string;
  scope?: string;
}

export function buildOidcConfiguration(
  runtimeConfig?: RuntimeOidcConfig,
  fallbackOidc: typeof environment.oidc = environment.oidc,
): OpenIdConfiguration {
  const origin = typeof window !== 'undefined' ? window.location.origin : 'http://localhost:4200';
  const authority = runtimeConfig?.authority?.trim() || fallbackOidc.authority.trim();
  if (!authority) {
    throw new Error('OIDC authority is not configured.');
  }

  return {
    authority,
    redirectUrl: origin,
    postLogoutRedirectUri: origin,
    clientId: runtimeConfig?.clientId?.trim() || fallbackOidc.clientId,
    scope: runtimeConfig?.scope?.trim() || fallbackOidc.scope,
    responseType: 'code',
    silentRenew: true,
    useRefreshToken: true,
    logLevel: LogLevel.Warn,
  };
}

export function oidcConfigLoaderFactory(
  httpBackend: HttpBackend,
  env: typeof environment = environment,
): StsConfigHttpLoader {
  // Bypass HTTP interceptors (notably authInterceptor) to avoid circular token lookup during OIDC bootstrap.
  const http = new HttpClient(httpBackend);
  const config$ = http.get<RuntimeOidcConfig>(`${env.apiBaseUrl}/api/identity/oidc-config`).pipe(
    map((cfg) => buildOidcConfiguration(cfg, env.oidc)),
    catchError((err: unknown) => {
      if (env.oidc.authority.trim()) {
        return of(buildOidcConfiguration(undefined, env.oidc));
      }

      return throwError(() => err);
    }),
  );

  return new StsConfigHttpLoader(config$);
}

export const appConfig: ApplicationConfig = {
  providers: [
    provideBrowserGlobalErrorListeners(),
    provideHttpClient(
      withInterceptors([
        ...getDemoInterceptors(),
        authInterceptor,
        traceparentInterceptor,
      ]),
    ),
    provideRouter(routes),
    provideAppInitializer(() => inject(AuthService).initialize()),
    ...getDemoProviders(),
    ...(environment.demoMode
      ? []
      : [
          provideAuth({
            loader: {
              provide: StsConfigLoader,
              useFactory: oidcConfigLoaderFactory,
              deps: [HttpBackend],
            },
          }),
        ]),
  ],
};
