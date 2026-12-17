import { Injectable, OnDestroy, inject, signal } from '@angular/core';
import { environment } from '../../../environments/environment';
import { AuthService } from '../auth/auth.service';
import { DEMO_RUNTIME } from '../demo/demo-runtime.token';
import { ApprovalStatusChangedEvent } from './approval.models';

export interface ParsedSseFrame {
  id?: string;
  event?: string;
  data?: string;
}

export class ApprovalSseFrameParser {
  private buffer = '';

  push(chunk: string): ParsedSseFrame[] {
    this.buffer += chunk;
    const frames: ParsedSseFrame[] = [];

    while (true) {
      const idxLf = this.buffer.indexOf('\n\n');
      const idxCrlf = this.buffer.indexOf('\r\n\r\n');
      let sepIndex = -1;
      let sepLength = 0;

      if (idxLf !== -1 && (idxCrlf === -1 || idxLf < idxCrlf)) {
        sepIndex = idxLf;
        sepLength = 2;
      } else if (idxCrlf !== -1) {
        sepIndex = idxCrlf;
        sepLength = 4;
      }

      if (sepIndex === -1) {
        break;
      }

      const rawFrame = this.buffer.slice(0, sepIndex);
      this.buffer = this.buffer.slice(sepIndex + sepLength);
      const parsed = this.parseFrame(rawFrame);
      if (parsed) {
        frames.push(parsed);
      }
    }

    return frames;
  }

  private parseFrame(rawFrame: string): ParsedSseFrame | null {
    const lines = rawFrame.split(/\r?\n/);
    let id: string | undefined;
    let event: string | undefined;
    const dataLines: string[] = [];

    for (const line of lines) {
      if (line.startsWith(':')) {
        continue;
      }
      if (line.startsWith('id:')) {
        id = line.slice(3).trim();
      } else if (line.startsWith('event:')) {
        event = line.slice(6).trim();
      } else if (line.startsWith('data:')) {
        dataLines.push(line.slice(5).trimStart());
      }
    }

    if (dataLines.length === 0) {
      return null;
    }

    return { id, event, data: dataLines.join('\n') };
  }
}

@Injectable({
  providedIn: 'root',
})
export class ApprovalRealtimeService implements OnDestroy {
  private readonly auth = inject(AuthService);
  private readonly demoRuntime = inject(DEMO_RUNTIME, { optional: true });
  private readonly url = `${environment.apiBaseUrl}/api/approvals/stream`;

  private activeController: AbortController | null = null;
  private demoUnsubscribe: (() => void) | null = null;
  private subscriberCount = 0;
  private lastEventId: string | null = null;
  private readonly listeners = new Set<(evt: ApprovalStatusChangedEvent) => void>();

  readonly connected = signal(false);
  readonly latestEvent = signal<ApprovalStatusChangedEvent | null>(null);

  subscribe(listener: (evt: ApprovalStatusChangedEvent) => void): () => void {
    this.listeners.add(listener);
    this.subscriberCount++;
    if (this.subscriberCount === 1) {
      if (environment.demoMode && this.demoRuntime) {
        this.connected.set(true);
        this.demoUnsubscribe = this.demoRuntime.subscribeApprovalEvents((evt) => {
          this.latestEvent.set(evt);
          for (const sub of this.listeners) {
            sub(evt);
          }
        });
      } else {
        this.startLoop();
      }
    }

    return () => {
      this.listeners.delete(listener);
      this.subscriberCount = Math.max(0, this.subscriberCount - 1);
      if (this.subscriberCount === 0) {
        this.stopLoop();
      }
    };
  }

  ngOnDestroy(): void {
    this.stopLoop();
    this.listeners.clear();
  }

  private startLoop(): void {
    if (this.activeController) {
      return;
    }
    this.activeController = new AbortController();
    void this.runReconnectLoop(this.activeController.signal);
  }

  private stopLoop(): void {
    this.demoUnsubscribe?.();
    this.demoUnsubscribe = null;
    this.activeController?.abort();
    this.activeController = null;
    this.connected.set(false);
  }

  private async runReconnectLoop(signal: AbortSignal): Promise<void> {
    let backoffMs = 500;
    while (!signal.aborted) {
      try {
        await this.connectOnce(signal);
        backoffMs = 500;
      } catch {
        this.connected.set(false);
      }

      if (signal.aborted) {
        break;
      }

      await this.delay(backoffMs, signal);
      backoffMs = Math.min(backoffMs * 2, 10000);
    }
  }

  private async connectOnce(signal: AbortSignal): Promise<void> {
    const token = await this.auth.getValidAccessToken();
    if (!token || signal.aborted) {
      return;
    }

    const headers: Record<string, string> = {
      Authorization: `Bearer ${token}`,
      Accept: 'text/event-stream',
    };
    if (this.lastEventId) {
      headers['Last-Event-ID'] = this.lastEventId;
    }

    const response = await fetch(this.url, {
      method: 'GET',
      headers,
      signal,
    });

    if (response.status === 401) {
      await this.auth.forceRefreshToken();
      throw new Error('Unauthorized');
    }

    if (!response.ok || !response.body) {
      throw new Error(`SSE stream failed with HTTP ${response.status}`);
    }

    this.connected.set(true);
    const reader = response.body.pipeThrough(new TextDecoderStream()).getReader();
    const parser = new ApprovalSseFrameParser();

    try {
      while (!signal.aborted) {
        const { done, value } = await reader.read();
        if (done) {
          break;
        }

        for (const frame of parser.push(value)) {
          if (frame.id) {
            this.lastEventId = frame.id;
          }
          if (frame.event === 'approval_status_changed' && frame.data) {
            const evt = JSON.parse(frame.data) as ApprovalStatusChangedEvent;
            this.latestEvent.set(evt);
            for (const listener of this.listeners) {
              listener(evt);
            }
          }
        }
      }
    } finally {
      reader.cancel().catch(() => undefined);
      this.connected.set(false);
    }
  }

  private delay(ms: number, signal: AbortSignal): Promise<void> {
    return new Promise((resolve) => {
      const timer = setTimeout(resolve, ms);
      signal.addEventListener(
        'abort',
        () => {
          clearTimeout(timer);
          resolve();
        },
        { once: true },
      );
    });
  }
}
