import { Component, ElementRef, afterRenderEffect, computed, inject, signal, viewChild } from '@angular/core';
import { ChatMessage } from '../../core/chat/chat-message';
import { ChatStreamHttpError } from '../../core/chat/chat-stream-http-error';
import { ChatStreamService } from '../../core/chat/chat-stream.service';

@Component({
  selector: 'app-chat',
  imports: [],
  templateUrl: './chat.component.html',
  styleUrl: './chat.component.css',
})
export class ChatComponent {
  private readonly chatStream = inject(ChatStreamService);
  private readonly conversationId = crypto.randomUUID();
  private readonly messageList = viewChild.required<ElementRef<HTMLElement>>('messageList');
  private abortController: AbortController | null = null;

  protected readonly messages = signal<ChatMessage[]>([]);
  protected readonly isStreaming = signal(false);
  protected readonly draft = signal('');
  protected readonly canSend = computed(() => !this.isStreaming() && this.draft().trim().length > 0);

  constructor() {
    afterRenderEffect(() => {
      this.messages();
      const list = this.messageList().nativeElement;
      list.scrollTop = list.scrollHeight;
    });
  }

  protected onDraftInput(event: Event): void {
    this.draft.set((event.target as HTMLTextAreaElement).value);
  }

  protected onKeydown(event: KeyboardEvent): void {
    if (event.key !== 'Enter' || event.shiftKey || event.isComposing) {
      return;
    }
    event.preventDefault();
    void this.send();
  }

  protected async send(): Promise<void> {
    const text = this.draft().trim();
    if (!text || this.isStreaming()) {
      return;
    }

    this.draft.set('');
    this.messages.update((messages) => [...messages, { role: 'user', text }, { role: 'assistant', text: '' }]);
    this.isStreaming.set(true);
    const controller = new AbortController();
    this.abortController = controller;

    try {
      for await (const event of this.chatStream.stream(this.conversationId, text, controller.signal)) {
        if (event.type === 'delta') {
          this.updateLastMessage((m) => ({ ...m, text: m.text + (event.content ?? '') }));
        } else if (event.type === 'error') {
          this.markLastAsError(event.content || 'The assistant reported an error.');
          break;
        } else if (event.type === 'done') {
          break;
        }
      }
    } catch (error) {
      if (controller.signal.aborted) {
        this.updateLastMessage((m) => ({ ...m, stopped: true }));
      } else {
        this.markLastAsError(ChatComponent.describeError(error));
      }
    } finally {
      this.abortController = null;
      this.isStreaming.set(false);
    }
  }

  protected stop(): void {
    this.abortController?.abort();
  }

  private updateLastMessage(change: (message: ChatMessage) => ChatMessage): void {
    this.messages.update((messages) => [...messages.slice(0, -1), change(messages[messages.length - 1])]);
  }

  private markLastAsError(errorText: string): void {
    this.updateLastMessage((m) => ({ ...m, text: m.text ? `${m.text}\n\n${errorText}` : errorText, isError: true }));
  }

  private static describeError(error: unknown): string {
    if (error instanceof ChatStreamHttpError) {
      return `Request failed (HTTP ${error.status}): ${ChatComponent.readProblem(error.status, error.body)}`;
    }
    if (error instanceof TypeError) {
      return 'Could not reach the Hemou API. Check that the backend is running and try again.';
    }
    return 'Something went wrong while streaming the response.';
  }

  // The API returns ProblemDetails; validation failures (400) carry the message under errors.message.
  private static readProblem(status: number, body: string): string {
    let problem: { detail?: unknown; title?: unknown; errors?: { message?: unknown } } | null = null;
    try {
      const parsed: unknown = JSON.parse(body);
      problem = typeof parsed === 'object' && parsed !== null ? parsed : null;
    } catch {
      // Not JSON (e.g. empty body or a proxy error page).
    }

    const validation = problem?.errors?.message;
    const candidates = [
      status === 400 && Array.isArray(validation) ? validation.filter((m) => typeof m === 'string').join(' ') : null,
      problem?.detail,
      problem?.title,
    ];
    const text = candidates.find((c): c is string => typeof c === 'string' && c.trim().length > 0);
    return text ?? 'No details provided.';
  }
}
