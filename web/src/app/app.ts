import { Component, computed, inject, signal } from '@angular/core';
import { RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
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

  protected readonly primaryLinks = ['library', 'code', 'contracts', 'impact'];
  protected readonly secondaryLinks = computed(() => {
    const links = ['privacy'];
    if (this.auth.hasAnyRole(['Approver', 'Admin'])) links.push('approvals');
    if (this.auth.hasAnyRole(['DocumentController', 'Admin'])) links.push('review');
    if (this.auth.hasAnyRole(['Admin'])) links.push('jobs', 'admin', 'audit', 'evaluation');
    return links;
  });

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