import { Injectable } from '@angular/core';
import { environment } from '../../../environments/environment';
import { ChatStreamEvent } from './chat-stream-event';
import { ChatStreamHttpError } from './chat-stream-http-error';
import { SseParser } from './sse-parser';

@Injectable({
  providedIn: 'root',
})
export class ChatStreamService {
  private readonly url = `${environment.apiBaseUrl}/api/chat/stream`;

  // fetch() instead of EventSource so we can POST a body and, later, send an Authorization header.
  async *stream(conversationId: string, message: string, signal?: AbortSignal): AsyncIterable<ChatStreamEvent> {
    const response = await fetch(this.url, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json', Accept: 'text/event-stream' },
      body: JSON.stringify({ conversationId, message }),
      signal,
    });

    if (!response.ok) {
      throw new ChatStreamHttpError(response.status, await response.text());
    }
    if (!response.body) {
      throw new Error('The chat stream response has no body.');
    }

    const reader = response.body.pipeThrough(new TextDecoderStream()).getReader();
    const parser = new SseParser();
    try {
      while (true) {
        const { done, value } = await reader.read();
        if (done) {
          return;
        }
        yield* parser.push(value);
      }
    } finally {
      // Closes the connection if the consumer stops early (e.g. after "done").
      reader.cancel().catch(() => undefined);
    }
  }
}
