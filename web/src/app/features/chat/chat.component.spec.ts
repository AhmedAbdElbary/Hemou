import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { vi } from 'vitest';
import { ChatStreamEvent } from '../../core/chat/chat-stream-event';
import { ChatStreamHttpError } from '../../core/chat/chat-stream-http-error';
import { ChatFilterOptions, ChatStreamService } from '../../core/chat/chat-stream.service';
import { ChatComponent } from './chat.component';

class PausingChatStreamService {
  signal?: AbortSignal;

  async *stream(
    _conversationId: string,
    _message: string,
    signal?: AbortSignal,
    _filter?: ChatFilterOptions,
  ): AsyncIterable<ChatStreamEvent> {
    this.signal = signal;
    yield { type: 'delta', content: 'Partial answer' };
    await new Promise<never>((_, reject) =>
      signal?.addEventListener('abort', () => reject(new DOMException('Aborted', 'AbortError'))),
    );
  }
}

describe('ChatComponent', () => {
  let fixture: ComponentFixture<ChatComponent>;
  let service: PausingChatStreamService;

  const query = <T extends Element>(selector: string) => fixture.nativeElement.querySelector(selector) as T | null;

  beforeEach(async () => {
    service = new PausingChatStreamService();
    await TestBed.configureTestingModule({
      imports: [ChatComponent],
      providers: [provideRouter([]), { provide: ChatStreamService, useValue: service }],
    }).compileComponents();

    fixture = TestBed.createComponent(ChatComponent);
    await fixture.whenStable();
  });

  it('stops the stream without showing an error', async () => {
    const textarea = query<HTMLTextAreaElement>('textarea')!;
    textarea.value = 'Hello';
    textarea.dispatchEvent(new Event('input'));
    await fixture.whenStable();
    query<HTMLButtonElement>('button.send')!.click();

    await vi.waitFor(async () => {
      await fixture.whenStable();
      expect(query('.message.assistant .text')?.textContent).toBe('Partial answer');
    });

    query<HTMLButtonElement>('button.stop')!.click();

    await vi.waitFor(async () => {
      await fixture.whenStable();
      expect(query('button.stop')).toBeNull();
    });
    expect(service.signal?.aborted).toBe(true);
    expect(query('.message.error')).toBeNull();
    expect(query('.message.assistant .text')?.textContent).toBe('Partial answer');
    expect(query('.message.assistant .stopped')?.textContent).toContain('(stopped)');
  });

  it.each([
    [400, '{"title":"One or more validation errors occurred.","status":400,"errors":{"message":["Message must be between 1 and 8000 characters."]}}', 'Message must be between 1 and 8000 characters.'],
    [503, '{"title":"Service Unavailable","status":503,"detail":"AI provider unreachable at http://x"}', 'AI provider unreachable at http://x'],
    [503, '{"title":"Service Unavailable","status":503}', 'Service Unavailable'],
    [502, '<html>Bad Gateway</html>', 'No details provided.'],
    [500, '', 'No details provided.'],
  ])('shows a readable error for HTTP %i', async (status, body, expected) => {
    vi.spyOn(service, 'stream').mockImplementation(async function* () {
      throw new ChatStreamHttpError(status, body);
    });
    const textarea = query<HTMLTextAreaElement>('textarea')!;
    textarea.value = 'Hello';
    textarea.dispatchEvent(new Event('input'));
    await fixture.whenStable();
    query<HTMLButtonElement>('button.send')!.click();

    await vi.waitFor(async () => {
      await fixture.whenStable();
      expect(query('.message.error .text')?.textContent).toBe(`Request failed (HTTP ${status}): ${expected}`);
    });
    expect(query<HTMLButtonElement>('button.stop')).toBeNull();
  });

  it('shows an error state and re-enables input when stream ends at EOF without done or error', async () => {
    vi.spyOn(service, 'stream').mockImplementation(async function* () {
      yield { type: 'delta', content: 'Partial text' };
      throw new Error('The chat stream ended unexpectedly without a completion event.');
    });

    const textarea = query<HTMLTextAreaElement>('textarea')!;
    textarea.value = 'Hello';
    textarea.dispatchEvent(new Event('input'));
    await fixture.whenStable();
    query<HTMLButtonElement>('button.send')!.click();

    await vi.waitFor(async () => {
      await fixture.whenStable();
      expect(query('.message.error .text')?.textContent).toContain('Partial text');
      expect(query('.message.error .text')?.textContent).toContain('Something went wrong while streaming the response.');
    });

    expect(query<HTMLButtonElement>('button.stop')).toBeNull();
    expect(query<HTMLButtonElement>('button.send')).not.toBeNull();
  });

  it('sends selected code scope and renders code citations with CodeCitationsComponent', async () => {
    let capturedFilter: ChatFilterOptions | undefined;
    vi.spyOn(service, 'stream').mockImplementation(async function* (
      _cid,
      _msg,
      _sig,
      filter,
    ) {
      capturedFilter = filter;
      yield { type: 'delta', content: 'Validation is in OrderValidator.' };
      yield {
        type: 'citation',
        citation: {
          chunkId: 'c-code-1',
          documentId: 'cu-1',
          title: 'order-service/src/Orders/OrderValidator.cs',
          quoteSnippet: 'Validate(Order order)',
          code: {
            repositoryName: 'order-service',
            relativePath: 'src/Orders/OrderValidator.cs',
            commitSha: 'a1b2c3d4e5f6',
            startLine: 14,
            endLine: 42,
            symbolName: 'OrderValidator.Validate',
            citation: 'order-service/src/Orders/OrderValidator.cs:L14-L42@a1b2c3d4e5f6',
          },
        },
      };
      yield { type: 'done' };
    });

    query<HTMLButtonElement>('[data-testid="chat-scope-code"]')!.click();
    await fixture.whenStable();

    const textarea = query<HTMLTextAreaElement>('textarea')!;
    textarea.value = 'Where is order validation implemented?';
    textarea.dispatchEvent(new Event('input'));
    await fixture.whenStable();
    query<HTMLButtonElement>('button.send')!.click();

    await vi.waitFor(async () => {
      await fixture.whenStable();
      expect(query('.code-citation-chip')).not.toBeNull();
    });

    expect(capturedFilter?.scopes).toEqual(['code']);
    expect(query('.code-citation-chip')?.textContent).toContain(
      'order-service · src/Orders/OrderValidator.cs:L14-L42 · a1b2c3d',
    );
    expect(query('.code-citation-chip [data-testid="profile-badge"]')?.textContent).toBe('Code');
    expect(query('.citation-chip')).toBeNull();
  });

  it('defaults to Auto scope and renders profile-badged api, code, and docs citations', async () => {
    let capturedFilter: ChatFilterOptions | undefined;
    vi.spyOn(service, 'stream').mockImplementation(async function* (_cid, _msg, _sig, filter) {
      capturedFilter = filter;
      yield { type: 'delta', content: 'POST /api/v1/orders expects CreateOrderRequest.' };
      yield {
        type: 'citation',
        citation: {
          chunkId: 'c-api-1',
          documentId: 'contract-1',
          title: 'order-api.yaml',
          quoteSnippet: 'POST /api/v1/orders',
          indexProfile: 'api_specs',
          api: {
            contractId: 'contract-1',
            relativePath: 'contracts/order-api.yaml',
            commitSha: 'a1b2c3d4e5f6',
            operationIdentifier: 'createOrder',
            operationKind: 'HttpEndpoint',
            methodOrDirection: 'POST',
            pathOrTopic: '/api/v1/orders',
            citation: 'order-service/contracts/order-api.yaml#createOrder@a1b2c3d4e5f6',
          },
        },
      };
      yield {
        type: 'citation',
        citation: {
          chunkId: 'c-code-1',
          documentId: 'cu-1',
          title: 'OrderValidator.cs',
          quoteSnippet: 'public ValidationResult Validate(Order order)',
          indexProfile: 'code',
          code: {
            repositoryName: 'order-service',
            relativePath: 'src/Orders/OrderValidator.cs',
            commitSha: 'a1b2c3d4e5f6',
            startLine: 2,
            endLine: 3,
            symbolName: 'Validate',
            citation: 'order-service/src/Orders/OrderValidator.cs:L2-L3@a1b2c3d4e5f6',
          },
        },
      };
      yield {
        type: 'citation',
        citation: {
          chunkId: 'c-doc-1',
          documentId: 'doc-1',
          title: 'Ordering Guide',
          quoteSnippet: 'Orders are validated.',
          indexProfile: 'docs',
        },
      };
      yield { type: 'done' };
    });

    expect(query('[data-testid="chat-scope-auto"]')?.getAttribute('aria-pressed')).toBe('true');

    const textarea = query<HTMLTextAreaElement>('textarea')!;
    textarea.value = 'What payload does POST /api/v1/orders expect?';
    textarea.dispatchEvent(new Event('input'));
    await fixture.whenStable();
    query<HTMLButtonElement>('button.send')!.click();

    await vi.waitFor(async () => {
      await fixture.whenStable();
      expect(query('.api-citation-chip')).not.toBeNull();
    });

    expect(capturedFilter?.scopes ?? ['auto']).toEqual(['auto']);
    const apiChip = query<HTMLAnchorElement>('.api-citation-chip')!;
    expect(apiChip.textContent).toContain('POST /api/v1/orders · contracts/order-api.yaml');
    expect(apiChip.getAttribute('href')).toBe('/contracts/contract-1');
    expect(apiChip.querySelector('[data-testid="profile-badge"]')?.textContent).toBe('API Specs');
    expect(query('.citation-chip [data-testid="profile-badge"]')?.textContent).toBe('Docs');
    expect(fixture.nativeElement.querySelectorAll('.citation-chip')).toHaveLength(1);
    expect(apiChip.textContent?.trim()).toMatch(/^API Specs\[1\] /);
    expect(query('.code-citation-chip')?.textContent?.trim()).toMatch(/^Code\[2\] /);
    expect(query('.citation-chip')?.textContent?.trim()).toMatch(/^Docs\[3\] · Ordering Guide/);
  });

  it('links citations carrying a graph seed to the Impact Explorer without renumbering', async () => {
    vi.spyOn(service, 'stream').mockImplementation(async function* () {
      yield { type: 'delta', content: 'OrderPlaced is consumed by billing-service [2].' };
      yield {
        type: 'citation',
        citation: { chunkId: 'c-doc-1', documentId: 'doc-1', title: 'Ordering Guide', quoteSnippet: 'Orders.', indexProfile: 'docs' },
      };
      for (const chunkId of ['c-doc-2', 'c-doc-3']) {
        yield {
          type: 'citation',
          citation: {
            chunkId,
            documentId: chunkId,
            title: 'OrderPlaced schema',
            quoteSnippet: 'OrderPlaced',
            indexProfile: 'docs',
            graphSeedNodeId: 'node-orderplaced',
          },
        };
      }
      yield { type: 'done' };
    });

    const textarea = query<HTMLTextAreaElement>('textarea')!;
    textarea.value = 'What breaks if OrderPlaced changes?';
    textarea.dispatchEvent(new Event('input'));
    await fixture.whenStable();
    query<HTMLButtonElement>('button.send')!.click();

    await vi.waitFor(async () => {
      await fixture.whenStable();
      expect(query('.impact-link')).not.toBeNull();
    });

    const links = fixture.nativeElement.querySelectorAll('.impact-link') as NodeListOf<HTMLAnchorElement>;
    expect(links).toHaveLength(1);
    expect(links[0].getAttribute('href')).toBe('/impact/node-orderplaced');
    expect(links[0].textContent?.trim()).toBe('[2] Open in Impact Explorer');
    const chips = Array.from(fixture.nativeElement.querySelectorAll('.citation-chip') as NodeListOf<HTMLElement>);
    expect(chips.map((c) => c.textContent?.trim().slice(0, 7))).toEqual(['Docs[1]', 'Docs[2]', 'Docs[3]']);
  });
});
