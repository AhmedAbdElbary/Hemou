import { Injectable, inject } from '@angular/core';
import { environment } from '../../../environments/environment';
import { AuthService } from '../auth/auth.service';
import { I18nService } from '../i18n/i18n.service';
import { ChatStreamEvent } from './chat-stream-event';
import { ChatStreamHttpError } from './chat-stream-http-error';
import { SseParser } from './sse-parser';

export type ChatMode = 'docs' | 'code';

export interface ChatFilterOptions {
  mode?: ChatMode;
  documentType?: string | null;
  source?: string | null;
  includeSuperseded?: boolean;
}

@Injectable({
  providedIn: 'root',
})
export class ChatStreamService {
  private readonly auth = inject(AuthService);
  private readonly i18n = inject(I18nService);
  private readonly url = `${environment.apiBaseUrl}/api/chat/stream`;

  async *stream(
    conversationId: string,
    message: string,
    signal?: AbortSignal,
    filter?: ChatFilterOptions,
  ): AsyncIterable<ChatStreamEvent> {
    let token = await this.auth.getValidAccessToken();
    let response = await this.openFetch(conversationId, message, token, signal, filter);

    if (response.status === 401) {
      const refreshed = await this.auth.forceRefreshToken();
      if (!refreshed) {
        throw new ChatStreamHttpError(401, await response.text());
      }
      token = refreshed;
      response = await this.openFetch(conversationId, message, token, signal, filter);
      if (response.status === 401) {
        this.auth.promptRelogin();
        throw new ChatStreamHttpError(401, await response.text());
      }
    }

    if (!response.ok) {
      throw new ChatStreamHttpError(response.status, await response.text());
    }
    if (!response.body) {
      throw new Error('The chat stream response has no body.');
    }

    const reader = response.body.pipeThrough(new TextDecoderStream()).getReader();
    const parser = new SseParser();
    let receivedTerminalEvent = false;
    let handledSessionExpiry = false;
    try {
      while (true) {
        const { done, value } = await reader.read();
        if (done) {
          if (!receivedTerminalEvent) {
            if (!signal?.aborted && (await this.auth.isCurrentTokenExpiredOrMissing())) {
              handledSessionExpiry = true;
              this.auth.promptRelogin();
              throw new Error(this.i18n.t('chat.errors.sessionExpiredMidStream'));
            }
            throw new Error('The chat stream ended unexpectedly without a completion event.');
          }
          return;
        }
        for (const event of parser.push(value)) {
          if (event.type === 'done' || event.type === 'error') {
            receivedTerminalEvent = true;
          }
          yield event;
        }
      }
    } catch (err) {
      if (!handledSessionExpiry && !signal?.aborted && (await this.auth.isCurrentTokenExpiredOrMissing())) {
        this.auth.promptRelogin();
        throw new Error(this.i18n.t('chat.errors.sessionExpiredMidStream'));
      }
      throw err;
    } finally {
      reader.cancel().catch(() => undefined);
    }
  }

  private openFetch(
    conversationId: string,
    message: string,
    token: string | null,
    signal?: AbortSignal,
    filter?: ChatFilterOptions,
  ): Promise<Response> {
    const headers: Record<string, string> = {
      'Content-Type': 'application/json',
      Accept: 'text/event-stream',
    };
    if (token) {
      headers['Authorization'] = `Bearer ${token}`;
    }

    return fetch(this.url, {
      method: 'POST',
      headers,
      body: JSON.stringify({
        conversationId,
        message,
        mode: filter?.mode ?? 'docs',
        documentType: filter?.documentType || null,
        source: filter?.source || null,
        includeSuperseded: filter?.includeSuperseded ?? false,
      }),
      signal,
    });
  }
}
