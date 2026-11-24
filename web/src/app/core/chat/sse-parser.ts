import { ChatStreamEvent } from './chat-stream-event';

/**
 * Incremental Server-Sent Events parser: feed it decoded text chunks in arrival order
 * and it returns the events of every frame completed so far.
 */
export class SseParser {
  private buffer = '';

  push(chunk: string): ChatStreamEvent[] {
    const raw = this.buffer + chunk;
    // A trailing '\r' may be the first half of a '\r\n' split across chunks, so hold it back.
    const heldCr = raw.endsWith('\r') ? '\r' : '';
    this.buffer = raw.slice(0, raw.length - heldCr.length).replace(/\r\n?/g, '\n');

    const events: ChatStreamEvent[] = [];
    let boundary = this.buffer.indexOf('\n\n');
    while (boundary >= 0) {
      const event = SseParser.parseFrame(this.buffer.slice(0, boundary));
      if (event) {
        events.push(event);
      }
      this.buffer = this.buffer.slice(boundary + 2);
      boundary = this.buffer.indexOf('\n\n');
    }

    this.buffer += heldCr;
    return events;
  }

  private static parseFrame(frame: string): ChatStreamEvent | null {
    const dataLines: string[] = [];
    for (const line of frame.split('\n')) {
      if (line.startsWith(':')) {
        continue;
      }
      const colon = line.indexOf(':');
      const field = colon < 0 ? line : line.slice(0, colon);
      if (field === 'data') {
        const value = colon < 0 ? '' : line.slice(colon + 1);
        dataLines.push(value.startsWith(' ') ? value.slice(1) : value);
      }
    }

    if (dataLines.length === 0) {
      return null;
    }

    try {
      const parsed: unknown = JSON.parse(dataLines.join('\n'));
      return typeof parsed === 'object' && parsed !== null && typeof (parsed as ChatStreamEvent).type === 'string'
        ? (parsed as ChatStreamEvent)
        : null;
    } catch {
      return null;
    }
  }
}
