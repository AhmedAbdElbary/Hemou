import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { App } from './app';
import { routes } from './app.routes';
import { AuthService } from './core/auth/auth.service';

describe('App', () => {
  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [App],
      providers: [provideRouter(routes)],
    }).compileComponents();
  });

  it('should create the app and render role-gated navigation links', () => {
    const auth = TestBed.inject(AuthService);
    const fixture = TestBed.createComponent(App);
    fixture.detectChanges();
    expect(fixture.componentInstance).toBeTruthy();

    let links = Array.from(fixture.nativeElement.querySelectorAll('nav a') as NodeListOf<HTMLAnchorElement>);
    expect(links.map((a) => a.textContent?.trim())).toEqual(['Chat', 'Library', 'Code', 'API Contracts', 'Impact Explorer', 'Privacy']);

    auth.setTestSession('eng-1', ['Engineer']);
    fixture.detectChanges();
    links = Array.from(fixture.nativeElement.querySelectorAll('nav a') as NodeListOf<HTMLAnchorElement>);
    expect(links.map((a) => a.textContent?.trim())).toEqual(['Chat', 'Library', 'Code', 'API Contracts', 'Impact Explorer', 'Privacy']);

    auth.setTestSession('admin-1', ['Admin']);
    fixture.detectChanges();

    links = Array.from(fixture.nativeElement.querySelectorAll('nav a') as NodeListOf<HTMLAnchorElement>);
    expect(links.map((a) => a.textContent?.trim())).toEqual(['Chat', 'Library', 'Code', 'API Contracts', 'Impact Explorer', 'Privacy', 'Approvals', 'Review', 'Jobs', 'Admin', 'Audit', 'Evaluation']);
    expect(links.map((a) => a.getAttribute('href'))).toEqual(['/', '/library', '/code', '/contracts', '/impact', '/privacy', '/approvals', '/review', '/jobs', '/admin', '/audit', '/evaluation']);
  });

  it('registers the privacy route with lazy loadComponent', async () => {
    const privacyRoute = routes.find((r) => r.path === 'privacy');
    expect(privacyRoute).toBeDefined();
    expect(typeof privacyRoute?.loadComponent).toBe('function');
    expect(privacyRoute?.canActivate?.length).toBe(1);
    const loaded = await privacyRoute!.loadComponent!();
    expect(loaded).toBeTruthy();
  });
});
