import { provideHttpClient, withInterceptors } from '@angular/common/http';
import {
  ApplicationConfig,
  inject,
  provideAppInitializer,
  provideBrowserGlobalErrorListeners,
} from '@angular/core';
import { provideRouter } from '@angular/router';
import { LogLevel, provideAuth } from 'angular-auth-oidc-client';

import { environment } from '../environments/environment';
import { authInterceptor } from './core/auth/auth.interceptor';
import { AuthService } from './core/auth/auth.service';
import { traceparentInterceptor } from './core/observability/traceparent.interceptor';
import { routes } from './app.routes';

export const appConfig: ApplicationConfig = {
  providers: [
    provideBrowserGlobalErrorListeners(),
    provideHttpClient(withInterceptors([authInterceptor, traceparentInterceptor])),
    provideRouter(routes),
    provideAppInitializer(() => inject(AuthService).initialize()),
    provideAuth({
      config: {
        authority: environment.oidc.authority,
        redirectUrl: typeof window !== 'undefined' ? window.location.origin : 'http://localhost:4200',
        postLogoutRedirectUri:
          typeof window !== 'undefined' ? window.location.origin : 'http://localhost:4200',
        clientId: environment.oidc.clientId,
        scope: environment.oidc.scope,
        responseType: 'code',
        silentRenew: true,
        useRefreshToken: true,
        logLevel: LogLevel.Warn,
      },
    }),
  ],
};
