import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { CitationEventDto } from '../../../core/chat/chat-stream-event';
import { CodeCitationsComponent } from './code-citations.component';

describe('CodeCitationsComponent', () => {
  let fixture: ComponentFixture<CodeCitationsComponent>;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [CodeCitationsComponent],
      providers: [provideRouter([])],
    }).compileComponents();

    fixture = TestBed.createComponent(CodeCitationsComponent);
  });

  it('formats code citations as repo/path:Lx-Ly@commit and links to snapshot preview route', async () => {
    const citations: CitationEventDto[] = [
      {
        chunkId: 'chunk-1',
        documentId: 'cu-1',
        title: 'order-service/src/Orders/OrderValidator.cs',
        quoteSnippet: 'public ValidationResult Validate(Order order)',
        code: {
          repositoryName: 'order-service',
          relativePath: 'src/Orders/OrderValidator.cs',
          commitSha: 'a1b2c3d4e5f60000',
          startLine: 14,
          endLine: 42,
          symbolName: 'OrderValidator.Validate',
          citation: 'order-service/src/Orders/OrderValidator.cs:L14-L42@a1b2c3d4e5f60000',
        },
      },
    ];

    fixture.componentRef.setInput('citations', citations);
    fixture.detectChanges();
    await fixture.whenStable();

    const link = fixture.nativeElement.querySelector('a.code-citation-chip') as HTMLAnchorElement | null;
    expect(link).not.toBeNull();
    expect(link!.textContent).toContain('order-service · src/Orders/OrderValidator.cs:L14-L42 · a1b2c3d');
    expect(link!.getAttribute('data-citation')).toBe(
      'order-service/src/Orders/OrderValidator.cs:L14-L42@a1b2c3d4e5f60000',
    );
    expect(link!.getAttribute('href')).toBe(
      '/code/order-service/a1b2c3d4e5f60000/src/Orders/OrderValidator.cs?L=14-42',
    );
  });

  it('ignores non-code citations', async () => {
    fixture.componentRef.setInput('citations', [
      {
        chunkId: 'doc-1',
        documentId: 'd-1',
        title: 'Design Spec',
        quoteSnippet: 'Section 1',
        code: null,
      },
    ]);
    fixture.detectChanges();
    await fixture.whenStable();

    expect(fixture.nativeElement.querySelector('.code-citations')).toBeNull();
  });
});
