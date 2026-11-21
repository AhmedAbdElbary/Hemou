import { HttpClient, provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { ActivatedRouteSnapshot, Router, RouterStateSnapshot, UrlTree } from '@angular/router';
import { authInterceptor } from './auth.interceptor';
import { AuthService } from './auth.service';
import { roleGuard } from './role.guard';

describe('authInterceptor & roleGuard', () => {
  let http: HttpClient;
  let httpMock: HttpTestingController;
  let auth: AuthService;
  let router: Router;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(withInterceptors([authInterceptor])),
        provideHttpClientTesting(),
        {
          provide: AuthService,
          useValue: {
            isAuthenticated: vi.fn().mockReturnValue(true),
            hasAnyRole: vi.fn((roles: string[]) => roles.includes('Reader')),
            login: vi.fn(),
            getValidAccessToken: vi.fn().mockResolvedValue('api-jwt-123'),
          },
        },
      ],
    });
    http = TestBed.inject(HttpClient);
    httpMock = TestBed.inject(HttpTestingController);
    auth = TestBed.inject(AuthService);
    router = TestBed.inject(Router);
  });

  afterEach(() => {
    httpMock.verify();
  });

  it('attaches Bearer token to /api/ requests only and never to external URLs', async () => {
    http.get('/api/me').subscribe();
    await Promise.resolve();
    const apiReq = httpMock.expectOne('/api/me');
    expect(apiReq.request.headers.get('Authorization')).toBe('Bearer api-jwt-123');
    apiReq.flush({});

    http.get('https://external.example.com/data').subscribe();
    await Promise.resolve();
    const extReq = httpMock.expectOne('https://external.example.com/data');
    expect(extReq.request.headers.has('Authorization')).toBe(false);
    extReq.flush({});
  });

  it('roleGuard allows authorized roles and redirects unauthorized roles', () => {
    const allowedGuard = roleGuard(['Reader', 'Admin']);
    const allowedResult = TestBed.runInInjectionContext(() =>
      allowedGuard({} as ActivatedRouteSnapshot, {} as RouterStateSnapshot),
    );
    expect(allowedResult).toBe(true);

    const deniedGuard = roleGuard(['Admin']);
    const deniedResult = TestBed.runInInjectionContext(() =>
      deniedGuard({} as ActivatedRouteSnapshot, {} as RouterStateSnapshot),
    );
    expect(deniedResult).toBeInstanceOf(UrlTree);
    expect(router.serializeUrl(deniedResult as UrlTree)).toBe('/');
  });

  it('roleGuard triggers login when unauthenticated', () => {
    vi.mocked(auth.isAuthenticated).mockReturnValue(false);
    const guard = roleGuard(['Reader']);
    const result = TestBed.runInInjectionContext(() =>
      guard({} as ActivatedRouteSnapshot, {} as RouterStateSnapshot),
    );
    expect(result).toBe(false);
    expect(auth.login).toHaveBeenCalledTimes(1);
  });
});
