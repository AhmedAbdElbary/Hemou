import { HttpInterceptorFn } from '@angular/common/http';
import { isApiRequestUrl } from '../auth/auth.interceptor';

function randomHex(bytes: number): string {
  const arr = new Uint8Array(bytes);
  crypto.getRandomValues(arr);
  return Array.from(arr, (b) => b.toString(16).padStart(2, '0')).join('');
}

export function generateTraceparent(): string {
  return `00-${randomHex(16)}-${randomHex(8)}-01`;
}

export const traceparentInterceptor: HttpInterceptorFn = (req, next) => {
  if (!isApiRequestUrl(req.url) || req.headers.has('traceparent')) {
    return next(req);
  }

  return next(
    req.clone({
      setHeaders: {
        traceparent: generateTraceparent(),
      },
    }),
  );
};
