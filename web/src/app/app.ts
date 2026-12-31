import { Component, DestroyRef, computed, inject, signal } from '@angular/core';
import { Router, RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { environment } from '../environments/environment';
import { AuthService } from './core/auth/auth.service';
import { I18nService } from './core/i18n/i18n.service';

@Component({
  selector: 'app-root',
  imports: [RouterOutlet, RouterLink, RouterLinkActive],
  templateUrl: './app.html',
  styleUrl: './app.css'
})
export class App {
  protected readonly auth = inject(AuthService);
  protected readonly i18n = inject(I18nService);
  protected readonly isDemoMode = environment.demoMode;
  protected readonly demoBannerDismissed = signal(false);
  protected readonly menuOpen = signal(false);
  protected readonly nightMode = signal(false);
  private readonly themeKey = 'hemou.theme';
  private stopFollowing?: () => void;
  private readonly router = inject(Router);

  protected readonly currentPage = computed(() => {
    const path = this.router.lastSuccessfulNavigation()?.finalUrl?.root.children['primary']?.segments[0]?.path;
    return this.i18n.t(path === 'workflows' ? 'approvals.workflowTitle' : `nav.${path || 'chat'}`);
  });

  protected readonly primaryLinks = ['library', 'code', 'contracts', 'impact'];
  protected readonly secondaryLinks = computed(() => {
    const links = ['privacy'];
    if (this.auth.hasAnyRole(['Approver', 'Admin'])) links.push('approvals');
    if (this.auth.hasAnyRole(['DocumentController', 'Admin'])) links.push('review');
    if (this.auth.hasAnyRole(['Admin'])) links.push('jobs', 'admin', 'audit', 'evaluation');
    return links;
  });

  constructor() {
    const system = window.matchMedia?.('(prefers-color-scheme: dark)');
    let saved: string | null = null;
    try {
      saved = localStorage.getItem(this.themeKey);
    } catch (error) {
      if (!(error instanceof DOMException)) throw error;
      console.warn('Cannot read the saved Hemou theme.', error);
    }
    if (saved === 'dark' || saved === 'light') {
      this.applyTheme(saved === 'dark');
    } else {
      this.applyTheme(system?.matches ?? false);
      const followSystem = (event: MediaQueryListEvent) => this.applyTheme(event.matches);
      system?.addEventListener('change', followSystem);
      const stopFollowing = () => system?.removeEventListener('change', followSystem);
      inject(DestroyRef).onDestroy(stopFollowing);
      this.stopFollowing = stopFollowing;
    }
  }

  protected toggleTheme(): void {
    this.stopFollowing?.();
    this.applyTheme(!this.nightMode());
    try {
      localStorage.setItem(this.themeKey, this.nightMode() ? 'dark' : 'light');
    } catch (error) {
      if (!(error instanceof DOMException)) throw error;
      console.warn('Cannot save the Hemou theme in this browser.', error);
    }
  }

  private applyTheme(dark: boolean): void {
    this.nightMode.set(dark);
    document.documentElement.dataset['theme'] = dark ? 'dark' : 'light';
  }

  protected dismissDemoBanner(): void {
    this.demoBannerDismissed.set(true);
  }

  protected dismissOutside(nav: HTMLElement, target: EventTarget | null): void {
    if (this.menuOpen() && target instanceof Node && !nav.contains(target)) {
      this.menuOpen.set(false);
    }
  }

  protected closeMenu(menu: HTMLButtonElement, more: HTMLButtonElement): void {
    if (this.menuOpen()) {
      this.menuOpen.set(false);
      (menu.offsetWidth ? menu : more).focus();
    }
  }
}