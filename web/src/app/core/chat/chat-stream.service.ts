import { Injectable, inject } from '@angular/core';
import { environment } from '../../../environments/environment';
import { AuthService } from '../auth/auth.service';
import { DEMO_RUNTIME } from '../demo/demo-runtime.token';
import { I18nService } from '../i18n/i18n.service';
import { ChatStreamEvent } from './chat-stream-event';
import { ChatStreamHttpError } from './chat-stream-http-error';
import { SseParser } from './sse-parser';

export type ChatScope = 'auto' | 'docs' | 'code' | 'api_specs';

export interface ChatFilterOptions {
  /** Empty/omitted means `['auto']` (router decides). */
  scopes?: ChatScope[];
  documentType?: string | null;
  source?: string | null;
  includeSuperseded?: boolean;
}

/** Normalizes a scope selection: `auto` is exclusive and an empty selection reverts to `auto`. */
export function normalizeScopes(scopes: readonly ChatScope[] | undefined): ChatScope[] {
  const specific = (scopes ?? []).filter((s): s is Exclude<ChatScope, 'auto'> => s !== 'auto');
  const unique = Array.from(new Set(specific));
  return unique.length === 0 ? ['auto'] : unique;
}

@Injectable({
  providedIn: 'root',
})
export class ChatStreamService {
  private readonly auth = inject(AuthService);
  private readonly i18n = inject(I18nService);
  private readonly demoRuntime = inject(DEMO_RUNTIME, { optional: true });
  private readonly url = `${environment.apiBaseUrl}/api/chat/stream`;

  async *stream(
    conversationId: string,
    message: string,
    signal?: AbortSignal,
    filter?: ChatFilterOptions,
  ): AsyncIterable<ChatStreamEvent> {
    if (environment.demoMode && this.demoRuntime) {
      yield* this.demoRuntime.streamChat(conversationId, message, signal, filter);
      return;
    }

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
        scopes: normalizeScopes(filter?.scopes),
        documentType: filter?.documentType || null,
        source: filter?.source || null,
        includeSuperseded: filter?.includeSuperseded ?? false,
      }),
      signal,
    });
  }
}
