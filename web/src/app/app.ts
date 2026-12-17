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

  protected readonly canAccessReview = computed(() =>
    this.auth.hasAnyRole(['DocumentController', 'Admin']),
  );

  protected readonly canAccessJobs = computed(() =>
    this.auth.hasAnyRole(['Admin']),
  );

  protected readonly canAccessApprovals = computed(() =>
    this.auth.hasAnyRole(['Approver', 'Admin']),
  );

  protected readonly canAccessAudit = computed(() =>
    this.auth.hasAnyRole(['Admin']),
  );

  protected dismissDemoBanner(): void {
    this.demoBannerDismissed.set(true);
  }
}