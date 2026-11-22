import { HttpInterceptorFn } from '@angular/common/http';
import { inject } from '@angular/core';
import { from, switchMap } from 'rxjs';
import { environment } from '../../../environments/environment';
import { AuthService } from './auth.service';

export function isApiRequestUrl(url: string): boolean {
  if (url.startsWith('/api/')) {
    return true;
  }

  const base = environment.apiBaseUrl;
  if (base && url.startsWith(`${base}/api/`)) {
    return true;
  }

  return false;
}

export const authInterceptor: HttpInterceptorFn = (req, next) => {
  if (!isApiRequestUrl(req.url)) {
    return next(req);
  }

  const auth = inject(AuthService);
  return from(auth.getValidAccessToken()).pipe(
    switchMap((token) => {
      if (!token) {
        return next(req);
      }

      const authedReq = req.clone({
        setHeaders: {
          Authorization: `Bearer ${token}`,
        },
      });
      return next(authedReq);
    }),
  );
};
