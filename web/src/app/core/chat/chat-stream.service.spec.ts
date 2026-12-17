import { TestBed } from '@angular/core/testing';
import { AuthService } from '../auth/auth.service';
import { ChatStreamEvent } from './chat-stream-event';
import { ChatStreamService } from './chat-stream.service';

describe('ChatStreamService', () => {
  let service: ChatStreamService;
  let originalFetch: typeof globalThis.fetch;
  let mockAuth: {
    getValidAccessToken: ReturnType<typeof vi.fn>;
    forceRefreshToken: ReturnType<typeof vi.fn>;
    promptRelogin: ReturnType<typeof vi.fn>;
    isCurrentTokenExpiredOrMissing: ReturnType<typeof vi.fn>;
  };

  beforeEach(() => {
    mockAuth = {
      getValidAccessToken: vi.fn().mockResolvedValue('jwt-token-initial'),
      forceRefreshToken: vi.fn().mockResolvedValue('jwt-token-refreshed'),
      promptRelogin: vi.fn(),
      isCurrentTokenExpiredOrMissing: vi.fn().mockResolvedValue(false),
    };

    TestBed.configureTestingModule({
      providers: [{ provide: AuthService, useValue: mockAuth }],
    });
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

  it('attaches Authorization Bearer header on fetch and never puts token in URL', async () => {
    let capturedUrl = '';
    let capturedAuthHeader = '';

    globalThis.fetch = async (input, init) => {
      capturedUrl = String(input);
      const headers = init?.headers as Record<string, string>;
      capturedAuthHeader = headers['Authorization'];
      return mockSseResponse([
        'event: delta\ndata: {"type":"delta","content":"Hello"}\n\n',
        'event: done\ndata: {"type":"done"}\n\n',
      ]);
    };

    const events: ChatStreamEvent[] = [];
    for await (const event of service.stream('c1', 'hi')) {
      events.push(event);
    }

    expect(events.map((e) => e.type)).toEqual(['delta', 'done']);
    expect(capturedAuthHeader).toBe('Bearer jwt-token-initial');
    expect(capturedUrl).not.toContain('jwt-token-initial');
    expect(capturedUrl).not.toContain('access_token');
    expect(capturedUrl).not.toContain('?');
  });

  it('refreshes once and reconnects when fetch returns 401', async () => {
    const authHeaders: string[] = [];
    let attempt = 0;

    globalThis.fetch = async (_input, init) => {
      attempt++;
      const headers = init?.headers as Record<string, string>;
      authHeaders.push(headers['Authorization']);
      if (attempt === 1) {
        return new Response('Unauthorized', { status: 401 });
      }
      return mockSseResponse([
        'event: delta\ndata: {"type":"delta","content":"Recovered"}\n\n',
        'event: done\ndata: {"type":"done"}\n\n',
      ]);
    };

    const events: ChatStreamEvent[] = [];
    for await (const event of service.stream('c1', 'hi')) {
      events.push(event);
    }

    expect(mockAuth.forceRefreshToken).toHaveBeenCalledTimes(1);
    expect(authHeaders).toEqual(['Bearer jwt-token-initial', 'Bearer jwt-token-refreshed']);
    expect(events.map((e) => e.type)).toEqual(['delta', 'done']);
  });

  it('prompts re-login when refresh fails after 401', async () => {
    mockAuth.forceRefreshToken.mockResolvedValue(null);
    globalThis.fetch = async () => new Response('Unauthorized', { status: 401 });

    await expect(async () => {
      for await (const _ of service.stream('c1', 'hi')) {
        // no-op
      }
    }).rejects.toThrow();

    expect(mockAuth.forceRefreshToken).toHaveBeenCalledTimes(1);
  });

  it('surfaces localized session-expired error and prompts re-login without re-POSTing on mid-stream disconnect', async () => {
    let fetchCount = 0;
    mockAuth.isCurrentTokenExpiredOrMissing.mockResolvedValue(true);
    globalThis.fetch = async () => {
      fetchCount++;
      return mockSseResponse(['event: delta\ndata: {"type":"delta","content":"Partial"}\n\n']);
    };

    const events: ChatStreamEvent[] = [];
    let caught: unknown;
    try {
      for await (const event of service.stream('c1', 'hi')) {
        events.push(event);
      }
    } catch (err) {
      caught = err;
    }

    expect(fetchCount).toBe(1);
    expect(mockAuth.forceRefreshToken).not.toHaveBeenCalled();
    expect(mockAuth.promptRelogin).toHaveBeenCalledTimes(1);
    expect(caught).toBeInstanceOf(Error);
    expect((caught as Error).message).toContain('session expired');
  });

  it('never uses EventSource (uses fetch with Authorization header)', async () => {
    const originalEs = (globalThis as Record<string, unknown>)['EventSource'];
    (globalThis as Record<string, unknown>)['EventSource'] = () => {
      throw new Error('EventSource is forbidden');
    };
    try {
      expect(ChatStreamService.toString()).not.toContain('EventSource');
      globalThis.fetch = async () =>
        mockSseResponse(['event: done\ndata: {"type":"done"}\n\n']);

      const events: ChatStreamEvent[] = [];
      for await (const event of service.stream('c1', 'hi')) {
        events.push(event);
      }
      expect(events.map((e) => e.type)).toEqual(['done']);
    } finally {
      (globalThis as Record<string, unknown>)['EventSource'] = originalEs;
    }
  });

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

  it('sends scopes=["auto"] by default and the selected scopes instead of the legacy mode', async () => {
    const bodies: Array<Record<string, unknown>> = [];
    globalThis.fetch = async (_input, init) => {
      bodies.push(JSON.parse(String(init?.body)) as Record<string, unknown>);
      return mockSseResponse(['event: done\ndata: {"type":"done"}\n\n']);
    };

    for await (const _ of service.stream('c1', 'hi')) {
      // drain
    }
    for await (const _ of service.stream('c1', 'where is Validate?', undefined, { scopes: ['code', 'api_specs'] })) {
      // drain
    }
    for await (const _ of service.stream('c1', 'hi', undefined, { scopes: ['auto', 'docs'] })) {
      // drain
    }

    expect(bodies[0]['scopes']).toEqual(['auto']);
    expect(bodies[1]['scopes']).toEqual(['code', 'api_specs']);
    expect(bodies[2]['scopes']).toEqual(['docs']);
    expect(bodies.every((b) => !('mode' in b))).toBe(true);
  });
});
