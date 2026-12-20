import { HttpErrorResponse } from '@angular/common/http';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { of, throwError } from 'rxjs';
import { vi } from 'vitest';
import { ContractsApiService } from '../../core/contracts/contracts-api.service';
import { ApiContractDetailDto } from '../../core/contracts/contracts.models';
import { ApiContractsComponent } from './api-contracts.component';

const CONTRACT_ID = 'c0000000-0000-0000-0000-000000000001';

function detailFixture(): ApiContractDetailDto {
  return {
    id: CONTRACT_ID,
    repositoryId: 'repo-1',
    sourceName: 'order-service',
    relativePath: 'contracts/order-api.yaml',
    contractKind: 'OpenApi',
    specVersion: '3.1.0',
    title: 'Order API',
    version: '1.0.0',
    commitSha: 'a1b2c3d4e5f6',
    fileHash: 'hash',
    dependencyFingerprint: 'fp',
    updatedAtUtc: '2026-12-01T00:00:00Z',
    securitySchemes: [
      {
        name: 'oauth',
        type: 'OAuth2',
        rawType: 'oauth2',
        in: null,
        parameterName: null,
        scheme: null,
        bearerFormat: null,
        openIdConnectUrl: null,
        scopes: ['orders:write', 'orders:read'],
      },
    ],
    operations: [
      {
        id: 'op-1',
        identifier: 'createOrder',
        operationKind: 'HttpEndpoint',
        methodOrDirection: 'POST',
        pathOrTopic: '/api/v1/orders',
        summary: 'Create an order',
        requestSchema: { type: 'object', required: ['order_id'], properties: { order_id: { type: 'string' } } },
        responseSchema: { type: 'object' },
        effectiveAuth: {
          kind: 'requirements',
          alternatives: [
            [{ scheme: 'oauth', scopes: ['orders:write'] }],
            [
              { scheme: 'apiKey', scopes: [] },
              { scheme: 'mtls', scopes: [] },
            ],
          ],
        },
      },
      {
        id: 'op-2',
        identifier: 'getHealth',
        operationKind: 'HttpEndpoint',
        methodOrDirection: 'GET',
        pathOrTopic: '/health',
        summary: null,
        requestSchema: null,
        responseSchema: null,
        effectiveAuth: { kind: 'anonymous' },
      },
      {
        id: 'op-3',
        identifier: 'listStock',
        operationKind: 'HttpEndpoint',
        methodOrDirection: 'GET',
        pathOrTopic: '/api/v1/inventory',
        summary: null,
        requestSchema: null,
        responseSchema: null,
        effectiveAuth: { kind: 'unknown' },
      },
      {
        id: 'op-4',
        identifier: 'order.created.send',
        operationKind: 'AsyncChannel',
        methodOrDirection: 'send',
        pathOrTopic: 'order.created',
        summary: null,
        requestSchema: null,
        responseSchema: null,
        effectiveAuth: null,
      },
    ],
  };
}

describe('ApiContractsComponent', () => {
  let mockApi: { listContracts: ReturnType<typeof vi.fn>; getContract: ReturnType<typeof vi.fn> };

  beforeEach(async () => {
    mockApi = {
      listContracts: vi.fn().mockReturnValue(
        of({
          items: [
            {
              id: CONTRACT_ID,
              repositoryId: 'repo-1',
              sourceName: 'order-service',
              relativePath: 'contracts/order-api.yaml',
              contractKind: 'OpenApi',
              specVersion: '3.1.0',
              title: 'Order API',
              version: '1.0.0',
              commitSha: 'a1b2c3d4e5f6',
              operationCount: 4,
              updatedAtUtc: '2026-12-01T00:00:00Z',
            },
          ],
          totalCount: 45,
          page: 1,
          pageSize: 20,
        }),
      ),
      getContract: vi.fn().mockReturnValue(of(detailFixture())),
    };

    await TestBed.configureTestingModule({
      providers: [
        provideRouter([
          { path: 'contracts', component: ApiContractsComponent },
          { path: 'contracts/:id', component: ApiContractsComponent },
        ]),
        { provide: ContractsApiService, useValue: mockApi },
      ],
    }).compileComponents();
  });

  it('lists contracts, filters by kind and path, and pages', async () => {
    const harness = await RouterTestingHarness.create();
    await harness.navigateByUrl('/contracts', ApiContractsComponent);
    harness.detectChanges();
    const root = harness.routeNativeElement!;

    expect(mockApi.listContracts).toHaveBeenLastCalledWith({ page: 1, pageSize: 20, kind: undefined, path: undefined });
    const item = root.querySelector('.contract-item') as HTMLAnchorElement;
    expect(item.textContent).toContain('Order API');
    expect(item.getAttribute('href')).toBe(`/contracts/${CONTRACT_ID}`);
    expect(root.querySelector('[data-testid="contracts-pager-status"]')?.textContent).toContain('Page 1 / 3');

    const kind = root.querySelector('[data-testid="contract-kind-filter"]') as HTMLSelectElement;
    kind.value = 'AsyncApi';
    kind.dispatchEvent(new Event('change'));
    const pathInput = root.querySelector('input.filter-input') as HTMLInputElement;
    pathInput.value = 'contracts/';
    pathInput.dispatchEvent(new Event('input'));
    (root.querySelector('form.contract-filters') as HTMLFormElement).dispatchEvent(new Event('submit'));
    expect(mockApi.listContracts).toHaveBeenLastCalledWith({ page: 1, pageSize: 20, kind: 'AsyncApi', path: 'contracts/' });

    harness.detectChanges();
    (root.querySelectorAll('.pager-btn')[1] as HTMLButtonElement).click();
    expect(mockApi.listContracts).toHaveBeenLastCalledWith({ page: 2, pageSize: 20, kind: 'AsyncApi', path: 'contracts/' });
  });

  it('renders grouped operations, schema viewer, security schemes, and accurate effective auth', async () => {
    const harness = await RouterTestingHarness.create();
    await harness.navigateByUrl(`/contracts/${CONTRACT_ID}`, ApiContractsComponent);
    harness.detectChanges();
    const root = harness.routeNativeElement!;

    expect(mockApi.getContract).toHaveBeenCalledWith(CONTRACT_ID);
    expect(root.querySelector('[data-group="HttpEndpoint"] h3')?.textContent).toContain('HTTP endpoints (3)');
    expect(root.querySelector('[data-group="AsyncChannel"] h3')?.textContent).toContain('Async channels (1)');
    expect(root.querySelector('[data-testid="security-scheme"]')?.textContent).toContain('scopes: orders:write, orders:read');

    const create = root.querySelector('[data-operation="createOrder"]')!;
    expect(create.querySelector('.method-badge')?.textContent?.trim()).toBe('POST');
    expect(create.querySelector('.operation-path')?.textContent).toBe('/api/v1/orders');
    expect(create.querySelector('[data-testid="request-schema"] pre')?.textContent).toContain('"order_id"');

    const createAuth = create.querySelector('[data-testid="effective-auth"]')!;
    expect(createAuth.getAttribute('data-auth-kind')).toBe('requirements');
    const groups = createAuth.querySelectorAll('[data-testid="auth-alternative"]');
    expect(groups).toHaveLength(2);
    expect(groups[0].textContent).toContain('oauth');
    expect(groups[0].textContent).toContain('[orders:write]');
    expect(groups[1].querySelector('.auth-and')?.textContent).toBe('AND');
    expect(createAuth.querySelector('.auth-or')?.textContent).toBe('OR');

    const health = root.querySelector('[data-operation="getHealth"] [data-testid="effective-auth"]')!;
    expect(health.getAttribute('data-auth-kind')).toBe('anonymous');
    expect(health.textContent).toContain('Anonymous (explicit)');

    for (const id of ['listStock', 'order.created.send']) {
      const auth = root.querySelector(`[data-operation="${id}"] [data-testid="effective-auth"]`)!;
      expect(auth.getAttribute('data-auth-kind')).toBe('unknown');
      expect(auth.textContent).toContain('Unknown (not declared)');
      expect(auth.textContent).not.toContain('Anonymous');
    }
  });

  it('never renders requirements with no alternatives as anonymous', async () => {
    const detail = detailFixture();
    detail.operations = [{ ...detail.operations[0], effectiveAuth: { kind: 'requirements', alternatives: [] } }];
    mockApi.getContract.mockReturnValue(of(detail));

    const harness = await RouterTestingHarness.create();
    await harness.navigateByUrl(`/contracts/${CONTRACT_ID}`, ApiContractsComponent);
    harness.detectChanges();

    const auth = harness.routeNativeElement!.querySelector('[data-testid="effective-auth"]')!;
    expect(auth.getAttribute('data-auth-kind')).toBe('unknown');
  });

  it('shows a graceful message when the contract is missing or access is denied', async () => {
    mockApi.getContract.mockReturnValue(throwError(() => new HttpErrorResponse({ status: 404 })));

    const harness = await RouterTestingHarness.create();
    await harness.navigateByUrl(`/contracts/${CONTRACT_ID}`, ApiContractsComponent);
    harness.detectChanges();

    expect(harness.routeNativeElement!.querySelector('[data-testid="contract-error"]')?.textContent).toContain(
      'not available or you do not have access',
    );
  });
});
