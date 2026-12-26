import { Injectable, inject, signal } from '@angular/core';
import { Router } from '@angular/router';
import { OidcSecurityService } from 'angular-auth-oidc-client';
import { firstValueFrom } from 'rxjs';
import { environment } from '../../../environments/environment';
import { DEMO_RUNTIME } from '../demo/demo-runtime.token';
import { HemouRole } from './auth.models';

const POST_LOGIN_REDIRECT_KEY = 'hemou.post_login_redirect';

const KNOWN_ROLES = new Set<HemouRole>([
  'Reader',
  'Engineer',
  'DocumentController',
  'Approver',
  'Admin',
]);

@Injectable({
  providedIn: 'root',
})
export class AuthService {
  private readonly demoRuntime = inject(DEMO_RUNTIME, { optional: true });
  private readonly isDemoMode = environment.demoMode || this.demoRuntime !== null;
  private readonly oidc = this.isDemoMode ? null : inject(OidcSecurityService, { optional: true });
  private readonly router = inject(Router, { optional: true });
  private initPromise: Promise<void> | null = null;

  readonly isAuthenticated = signal(false);
  readonly roles = signal<HemouRole[]>([]);
  readonly subject = signal<string | null>(null);
  readonly displayName = signal<string | null>(null);
  readonly requiresRelogin = signal(false);

  initialize(): Promise<void> {
    this.initPromise ??= this.runInitialize();
    return this.initPromise;
  }

  private async runInitialize(): Promise<void> {
    if (this.isDemoMode) {
      this.applyDemoSession();
      return;
    }

    if (!this.oidc) {
      return;
    }

    try {
      const loginResponse = await firstValueFrom(this.oidc.checkAuth());
      this.applyAuthState(
        loginResponse.isAuthenticated,
        loginResponse.accessToken,
        loginResponse.userData as Record<string, unknown> | undefined,
      );

      if (loginResponse.isAuthenticated && typeof sessionStorage !== 'undefined') {
        const redirectTarget = sessionStorage.getItem(POST_LOGIN_REDIRECT_KEY);
        sessionStorage.removeItem(POST_LOGIN_REDIRECT_KEY);
        if (redirectTarget && redirectTarget.startsWith('/') && !redirectTarget.startsWith('//')) {
          void this.router?.navigateByUrl(redirectTarget);
        }
      }
    } catch {
      this.clearState();
    }
  }

  login(redirectUrl?: string): void {
    this.requiresRelogin.set(false);
    if (this.isDemoMode) {
      this.applyDemoSession();
      if (redirectUrl && redirectUrl.startsWith('/') && !redirectUrl.startsWith('//')) {
        void this.router?.navigateByUrl(redirectUrl);
      }
      return;
    }

    if (
      redirectUrl &&
      redirectUrl.startsWith('/') &&
      !redirectUrl.startsWith('//') &&
      typeof sessionStorage !== 'undefined'
    ) {
      sessionStorage.setItem(POST_LOGIN_REDIRECT_KEY, redirectUrl);
    }
    this.oidc?.authorize();
  }

  async logout(): Promise<void> {
    this.clearState();
    if (this.isDemoMode) {
      return;
    }
    if (this.oidc) {
      await firstValueFrom(this.oidc.logoff());
    }
  }

  async getValidAccessToken(): Promise<string | null> {
    if (this.isDemoMode) {
      return this.isAuthenticated() ? 'demo-static-token' : null;
    }

    if (!this.oidc) {
      return null;
    }

    const token = await firstValueFrom(this.oidc.getAccessToken());
    if (!token) {
      return null;
    }

    if (this.isTokenExpiringSoon(token)) {
      return await this.forceRefreshToken();
    }

    return token;
  }

  async isCurrentTokenExpiredOrMissing(): Promise<boolean> {
    if (this.isDemoMode || !this.oidc) {
      return !this.isAuthenticated();
    }

    const token = await firstValueFrom(this.oidc.getAccessToken());
    return !token || this.isTokenExpiringSoon(token);
  }

  private applyDemoSession(): void {
    const user = this.demoRuntime?.user;
    if (!user) {
      return;
    }
    this.isAuthenticated.set(true);
    this.subject.set(user.subject);
    this.displayName.set(user.displayName);
    this.roles.set([...user.roles]);
    this.requiresRelogin.set(false);
  }

  async forceRefreshToken(): Promise<string | null> {
    if (!this.oidc) {
      this.promptRelogin();
      return null;
    }

    try {
      const refreshed = await firstValueFrom(this.oidc.forceRefreshSession());
      if (!refreshed.isAuthenticated || !refreshed.accessToken) {
        this.promptRelogin();
        return null;
      }

      this.applyAuthState(
        true,
        refreshed.accessToken,
        refreshed.userData as Record<string, unknown> | undefined,
      );
      this.requiresRelogin.set(false);
      return refreshed.accessToken;
    } catch {
      this.promptRelogin();
      return null;
    }
  }

  promptRelogin(): void {
    this.isAuthenticated.set(false);
    this.requiresRelogin.set(true);
  }

  hasAnyRole(requiredRoles: readonly HemouRole[]): boolean {
    if (requiredRoles.length === 0) {
      return this.isAuthenticated();
    }
    const userRoles = this.roles();
    return requiredRoles.some((r) => userRoles.includes(r));
  }

  setTestSession(subject: string, roles: HemouRole[], displayName?: string): void {
    this.isAuthenticated.set(true);
    this.subject.set(subject);
    this.displayName.set(displayName ?? subject);
    this.roles.set([...roles]);
    this.requiresRelogin.set(false);
  }

  private applyAuthState(
    authenticated: boolean,
    accessToken?: string,
    userData?: Record<string, unknown>,
  ): void {
    if (!authenticated || !accessToken) {
      this.clearState();
      return;
    }

    const payload = this.decodeJwtPayload(accessToken);
    const sub =
      (typeof payload?.['sub'] === 'string' ? payload['sub'] : null) ??
      (typeof userData?.['sub'] === 'string' ? userData['sub'] : null);

    const name =
      (typeof payload?.['preferred_username'] === 'string' ? payload['preferred_username'] : null) ??
      (typeof payload?.['name'] === 'string' ? payload['name'] : null) ??
      (typeof userData?.['preferred_username'] === 'string' ? userData['preferred_username'] : null) ??
      sub;

    const extractedRoles = this.extractRoles(payload, userData);

    this.isAuthenticated.set(true);
    this.subject.set(sub);
    this.displayName.set(name);
    this.roles.set(extractedRoles);
    this.requiresRelogin.set(false);
  }

  private clearState(): void {
    this.isAuthenticated.set(false);
    this.subject.set(null);
    this.displayName.set(null);
    this.roles.set([]);
  }

  private extractRoles(
    payload: Record<string, unknown> | null,
    userData?: Record<string, unknown>,
  ): HemouRole[] {
    const rawRoles: string[] = [];

    const realmAccess = payload?.['realm_access'] as { roles?: unknown } | undefined;
    if (Array.isArray(realmAccess?.roles)) {
      for (const r of realmAccess.roles) {
        if (typeof r === 'string') {
          rawRoles.push(r);
        }
      }
    }

    for (const source of [payload?.['roles'], userData?.['roles']]) {
      if (Array.isArray(source)) {
        for (const r of source) {
          if (typeof r === 'string') {
            rawRoles.push(r);
          }
        }
      }
    }

    return Array.from(new Set(rawRoles.filter((r): r is HemouRole => KNOWN_ROLES.has(r as HemouRole))));
  }

  private isTokenExpiringSoon(token: string): boolean {
    const payload = this.decodeJwtPayload(token);
    const exp = payload?.['exp'];
    if (typeof exp !== 'number') {
      return false;
    }
    const nowSeconds = Math.floor(Date.now() / 1000);
    return exp <= nowSeconds + 10;
  }

  private decodeJwtPayload(token: string): Record<string, unknown> | null {
    const parts = token.split('.');
    if (parts.length < 2) {
      return null;
    }
    try {
      const base64 = parts[1].replace(/-/g, '+').replace(/_/g, '/');
      const padded = base64.padEnd(base64.length + ((4 - (base64.length % 4)) % 4), '=');
      return JSON.parse(atob(padded)) as Record<string, unknown>;
    } catch {
      return null;
    }
  }
}
