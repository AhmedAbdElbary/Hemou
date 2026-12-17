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
            initialize: vi.fn().mockResolvedValue(undefined),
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

  it('roleGuard allows authorized roles and redirects unauthorized roles', async () => {
    const allowedGuard = roleGuard(['Reader', 'Admin']);
    const allowedResult = await TestBed.runInInjectionContext(() =>
      allowedGuard({} as ActivatedRouteSnapshot, { url: '/library' } as RouterStateSnapshot),
    );
    expect(allowedResult).toBe(true);

    const deniedGuard = roleGuard(['Admin']);
    const deniedResult = await TestBed.runInInjectionContext(() =>
      deniedGuard({} as ActivatedRouteSnapshot, { url: '/jobs' } as RouterStateSnapshot),
    );
    expect(deniedResult).toBeInstanceOf(UrlTree);
    expect(router.serializeUrl(deniedResult as UrlTree)).toBe('/');
  });

  it('roleGuard triggers login with target URL when unauthenticated', async () => {
    vi.mocked(auth.isAuthenticated).mockReturnValue(false);
    const guard = roleGuard(['Reader']);
    const result = await TestBed.runInInjectionContext(() =>
      guard({} as ActivatedRouteSnapshot, { url: '/library' } as RouterStateSnapshot),
    );
    expect(result).toBe(false);
    expect(auth.login).toHaveBeenCalledWith('/library');
  });

  it('roleGuard waits for unresolved initialize() before checking auth and allowing', async () => {
    let resolveInit!: () => void;
    const pendingInit = new Promise<void>((res) => {
      resolveInit = res;
    });
    let authed = false;
    vi.mocked(auth.initialize).mockReturnValue(pendingInit);
    vi.mocked(auth.isAuthenticated).mockImplementation(() => authed);

    const guard = roleGuard(['Reader']);
    const guardPromise = TestBed.runInInjectionContext(() =>
      guard({} as ActivatedRouteSnapshot, { url: '/library' } as RouterStateSnapshot),
    );

    await Promise.resolve();
    expect(auth.login).not.toHaveBeenCalled();

    authed = true;
    resolveInit();
    await expect(guardPromise).resolves.toBe(true);
    expect(auth.login).not.toHaveBeenCalled();
  });
});
