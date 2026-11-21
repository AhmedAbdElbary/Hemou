import { inject } from '@angular/core';
import { CanActivateFn, Router } from '@angular/router';
import { HemouRole } from './auth.models';
import { AuthService } from './auth.service';

export function roleGuard(requiredRoles: readonly HemouRole[] = []): CanActivateFn {
  return () => {
    const auth = inject(AuthService);
    const router = inject(Router);

    if (!auth.isAuthenticated()) {
      auth.login();
      return false;
    }

    if (requiredRoles.length > 0 && !auth.hasAnyRole(requiredRoles)) {
      return router.createUrlTree(['/']);
    }

    return true;
  };
}
