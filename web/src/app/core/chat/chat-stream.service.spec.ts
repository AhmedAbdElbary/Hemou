import { TestBed } from '@angular/core/testing';
import { ChatStreamEvent } from './chat-stream-event';
import { ChatStreamService } from './chat-stream.service';

describe('ChatStreamService', () => {
  let service: ChatStreamService;
  let originalFetch: typeof globalThis.fetch;

  beforeEach(() => {
    TestBed.configureTestingModule({});
    service = TestBed.inject(ChatStreamService);
    originalFetch = globalThis.fetch;
  });

  afterEach(() => {
    globalThis.fetch = originalFetch;
  });

  function mockSseResponse(chunks: string[]): Response {
    const encoder = new TextEncoder();
    const stream = new ReadableStream<Uint8Array>({
      start(controller) {
        for (const chunk of chunks) {
          controller.enqueue(encoder.encode(chunk));
        }
        controller.close();
      },
    });
    return new Response(stream, {
      status: 200,
      headers: { 'Content-Type': 'text/event-stream' },
    });
  }

  it('completes normally when a done event is received before EOF', async () => {
    globalThis.fetch = async () =>
      mockSseResponse([
        'event: delta\ndata: {"type":"delta","content":"Hello"}\n\n',
        'event: done\ndata: {"type":"done"}\n\n',
      ]);

    const events: ChatStreamEvent[] = [];
    for await (const event of service.stream('c1', 'hi')) {
      events.push(event);
    }

    expect(events.map((e) => e.type)).toEqual(['delta', 'done']);
  });

  it('throws an error when the stream ends (EOF) without a done or error event', async () => {
    globalThis.fetch = async () =>
      mockSseResponse(['event: delta\ndata: {"type":"delta","content":"Partial"}\n\n']);

    const events: ChatStreamEvent[] = [];
    let caughtError: unknown;
    try {
      for await (const event of service.stream('c1', 'hi')) {
        events.push(event);
      }
    } catch (err) {
      caughtError = err;
    }

    expect(events.map((e) => e.type)).toEqual(['delta']);
    expect(caughtError).toBeInstanceOf(Error);
  });
});
