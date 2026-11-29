import { HttpErrorResponse } from '@angular/common/http';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { of, throwError } from 'rxjs';
import { vi } from 'vitest';
import { CodeApiService } from '../../core/code/code-api.service';
import { codeSnapshotMatcher } from '../../app.routes';
import { CodeExplorerComponent } from './code-explorer.component';

describe('CodeExplorerComponent', () => {
  let fixture: ComponentFixture<CodeExplorerComponent>;
  let mockCodeApi: {
    listRepositories: ReturnType<typeof vi.fn>;
    searchSymbols: ReturnType<typeof vi.fn>;
    getSnapshot: ReturnType<typeof vi.fn>;
  };

  beforeEach(async () => {
    mockCodeApi = {
      listRepositories: vi.fn().mockReturnValue(
        of([
          {
            id: 'repo-1',
            name: 'order-service',
            remoteUrl: 'https://example.invalid/order-service.git',
            branch: 'main',
            lastSyncedCommitSha: 'abcdef1234567890',
            updatedAtUtc: '2026-12-01T00:00:00Z',
          },
        ]),
      ),
      searchSymbols: vi.fn().mockReturnValue(
        of([
          {
            id: 'sym-1',
            codeUnitId: 'cu-1',
            repositoryName: 'order-service',
            relativePath: 'src/Orders/OrderValidator.cs',
            kind: 'method',
            fullyQualifiedName: 'OrderService.Orders.OrderValidator.Validate',
            signature: 'public ValidationResult Validate(Order order)',
            docComment: 'Validates order fields.',
            startLine: 14,
            endLine: 42,
            commitSha: 'abcdef1234567890',
            citation: 'order-service/src/Orders/OrderValidator.cs:L14-L42@abcdef1234567890',
          },
        ]),
      ),
      getSnapshot: vi.fn().mockReturnValue(
        of({
          repositoryName: 'order-service',
          relativePath: 'src/Orders/OrderValidator.cs',
          commitSha: 'abcdef1234567890',
          language: 'csharp',
          lineCount: 3,
          content: 'namespace OrderService;\npublic class OrderValidator {\n}',
          lines: ['namespace OrderService;', 'public class OrderValidator {', '}'],
        }),
      ),
    };

    await TestBed.configureTestingModule({
      imports: [CodeExplorerComponent],
      providers: [
        provideRouter([
          { path: 'code', component: CodeExplorerComponent },
          { matcher: codeSnapshotMatcher, component: CodeExplorerComponent },
        ]),
        { provide: CodeApiService, useValue: mockCodeApi },
      ],
    }).compileComponents();
  });

  it('loads repositories and searches symbols', async () => {
    fixture = TestBed.createComponent(CodeExplorerComponent);
    fixture.detectChanges();
    await fixture.whenStable();

    const repoItems = fixture.nativeElement.querySelectorAll('.repo-item');
    expect(repoItems).toHaveLength(1);
    expect(repoItems[0].textContent).toContain('order-service');

    const input = fixture.nativeElement.querySelector('input.search-input') as HTMLInputElement;
    input.value = 'Validate';
    input.dispatchEvent(new Event('input'));
    const form = fixture.nativeElement.querySelector('form.search-bar') as HTMLFormElement;
    form.dispatchEvent(new Event('submit'));
    fixture.detectChanges();
    await fixture.whenStable();

    expect(mockCodeApi.searchSymbols).toHaveBeenCalledWith({
      q: 'Validate',
      repo: undefined,
      language: undefined,
      kind: undefined,
    });
    const symbolCard = fixture.nativeElement.querySelector('.symbol-card');
    expect(symbolCard?.textContent).toContain('OrderService.Orders.OrderValidator.Validate');
    expect(symbolCard?.textContent).toContain('order-service/src/Orders/OrderValidator.cs:L14-L42@abcdef1234567890');
  });

  it('renders snapshot preview with highlighted line range from route params', async () => {
    const harness = await RouterTestingHarness.create();
    await harness.navigateByUrl(
      '/code/order-service/abcdef1234567890/src/Orders/OrderValidator.cs?L=2-3',
      CodeExplorerComponent,
    );
    harness.detectChanges();

    expect(mockCodeApi.getSnapshot).toHaveBeenCalledWith(
      'order-service',
      'abcdef1234567890',
      'src/Orders/OrderValidator.cs',
    );
    const highlighted = harness.routeNativeElement!.querySelectorAll('.code-line.line-highlighted');
    expect(highlighted).toHaveLength(2);
    expect(highlighted[0].getAttribute('data-line')).toBe('2');
    expect(highlighted[1].getAttribute('data-line')).toBe('3');
  });

  it('shows graceful 404 message when snapshot is missing or access is denied', async () => {
    mockCodeApi.getSnapshot.mockReturnValue(
      throwError(() => new HttpErrorResponse({ status: 404, statusText: 'Not Found' })),
    );

    const harness = await RouterTestingHarness.create();
    await harness.navigateByUrl(
      '/code/order-service/abcdef1234567890/src/Orders/Missing.cs',
      CodeExplorerComponent,
    );
    harness.detectChanges();

    const errorEl = harness.routeNativeElement!.querySelector('[data-testid="snapshot-error"]');
    expect(errorEl?.textContent).toContain('not available or you do not have access');
  });
});
