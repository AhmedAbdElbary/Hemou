import { ChangeDetectorRef, Component, ElementRef, OnInit, afterRenderEffect, computed, inject, signal, viewChild } from '@angular/core';
import { DomSanitizer, SafeHtml } from '@angular/platform-browser';
import { RouterLink } from '@angular/router';
import { environment } from '../../../environments/environment';
import { ChatMessage } from '../../core/chat/chat-message';
import { CitationEventDto } from '../../core/chat/chat-stream-event';
import { ChatStreamHttpError } from '../../core/chat/chat-stream-http-error';
import { ChatFilterOptions, ChatStreamService } from '../../core/chat/chat-stream.service';
import { ConversationService, ConversationSummaryDto } from '../../core/chat/conversation.service';
import { I18nService } from '../../core/i18n/i18n.service';
import { sanitizeMarkdownToHtml } from '../../core/security/markdown-sanitizer';
import { SourcePreviewDrawerComponent } from '../preview/source-preview-drawer/source-preview-drawer.component';
import { ApprovalCardComponent } from '../approvals/approval-card/approval-card.component';
import { CodeCitationsComponent } from '../code/code-citations/code-citations.component';
import { ApiCitationsComponent } from '../contracts/api-citations/api-citations.component';
import { ChatFilterBarComponent } from './chat-filter-bar/chat-filter-bar.component';
import { CitationChipsComponent } from './citation-chips/citation-chips.component';
import { ConversationSidebarComponent } from './conversation-sidebar/conversation-sidebar.component';
import { FeedbackButtonsComponent } from './feedback-buttons/feedback-buttons.component';
import { ToolCallBadgeComponent } from './tool-call-badge/tool-call-badge.component';

const REDACTED_MARKER = '[Content redacted: source access revoked]';

@Component({
  selector: 'app-chat',
  imports: [
    ConversationSidebarComponent,
    ChatFilterBarComponent,
    CitationChipsComponent,
    CodeCitationsComponent,
    ApiCitationsComponent,
    SourcePreviewDrawerComponent,
    ToolCallBadgeComponent,
    ApprovalCardComponent,
    FeedbackButtonsComponent,
    RouterLink,
  ],
  templateUrl: './chat.component.html',
  styleUrl: './chat.component.css',
})
export class ChatComponent implements OnInit {
  private readonly chatStream = inject(ChatStreamService);
  private readonly conversationService = inject(ConversationService, { optional: true });
  private readonly sanitizer = inject(DomSanitizer);
  private readonly cdr = inject(ChangeDetectorRef);
  protected readonly i18n = inject(I18nService);

  private readonly messageList = viewChild.required<ElementRef<HTMLElement>>('messageList');
  private readonly historyToggle = viewChild<ElementRef<HTMLButtonElement>>('historyToggle');
  private abortController: AbortController | null = null;
  private lastFocusedElement: HTMLElement | null = null;
  private streamGeneration = 0;
  private initialDemoSelectionDone = false;

  // G2: Start with empty conversationId on first turn and reuse server-assigned ID from SSE.
  protected readonly conversationId = signal('');
  protected readonly conversations = signal<ConversationSummaryDto[]>([]);
  protected readonly historyOpen = signal(false);
  protected readonly filter = signal<ChatFilterOptions>({});
  protected readonly activeCitation = signal<CitationEventDto | null>(null);
  protected readonly messages = signal<ChatMessage[]>([]);
  protected readonly isStreaming = signal(false);
  protected readonly draft = signal('');
  protected readonly liveAnnouncement = signal('');
  protected readonly canSend = computed(() => !this.isStreaming() && this.draft().trim().length > 0);

  constructor() {
    afterRenderEffect(() => {
      const list = this.messageList().nativeElement;
      list.scrollTop = this.messages().length ? list.scrollHeight : 0;
    });
  }

  ngOnInit(): void {
    this.refreshConversations();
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

  protected onFilterChange(next: ChatFilterOptions): void {
    this.filter.set(next);
  }

  protected docCitations(message: ChatMessage): CitationEventDto[] {
    return (message.citations ?? []).filter((c) => !c.code && !c.api);
  }

  protected codeCitations(message: ChatMessage): CitationEventDto[] {
    return (message.citations ?? []).filter((c) => Boolean(c.code));
  }

  protected apiCitations(message: ChatMessage): CitationEventDto[] {
    return (message.citations ?? []).filter((c) => !c.code && Boolean(c.api));
  }

  protected citationNumbers(message: ChatMessage, subset: CitationEventDto[]): number[] {
    const all = message.citations ?? [];
    return subset.map((c) => all.indexOf(c) + 1);
  }

  /** One link per distinct graph seed, labelled with the global number of the first citation that carries it. */
  protected impactLinks(message: ChatMessage): { nodeId: string; number: number }[] {
    const links = new Map<string, number>();
    (message.citations ?? []).forEach((c, i) => {
      if (c.graphSeedNodeId && !links.has(c.graphSeedNodeId)) {
        links.set(c.graphSeedNodeId, i + 1);
      }
    });
    return Array.from(links, ([nodeId, number]) => ({ nodeId, number }));
  }

  protected newChat(): void {
    this.closeHistory();
    this.streamGeneration++;
    this.stop();
    this.isStreaming.set(false);
    this.conversationId.set('');
    this.messages.set([]);
    this.activeCitation.set(null);
    this.liveAnnouncement.set('');
  }

  protected selectConversation(id: string): void {
    this.closeHistory();
    if (!this.conversationService) {
      return;
    }
    this.streamGeneration++;
    this.stop();
    this.isStreaming.set(false);
    this.activeCitation.set(null);
    this.conversationService.get(id).subscribe({
      next: (detail) => {
        this.conversationId.set(detail.id);
        this.messages.set(
          detail.messages.map((m) => {
            const isRedacted = m.content.includes(REDACTED_MARKER);
            return {
              role: m.role,
              text: m.content,
              renderedHtml: m.role === 'assistant' && !isRedacted ? this.renderMarkdown(m.content) : undefined,
              citations: m.citations,
              isRedacted,
            };
          }),
        );
      },
      error: () => undefined,
    });
  }

  protected renameConversation(payload: { id: string; title: string }): void {
    this.conversationService?.rename(payload.id, payload.title).subscribe({
      next: () => this.refreshConversations(),
      error: () => undefined,
    });
  }

  protected deleteConversation(id: string): void {
    this.conversationService?.delete(id).subscribe({
      next: () => {
        if (this.conversationId() === id) {
          this.newChat();
        }
        this.refreshConversations();
      },
      error: () => undefined,
    });
  }

  protected openCitation(citation: CitationEventDto): void {
    this.lastFocusedElement = document.activeElement as HTMLElement | null;
    this.activeCitation.set(citation);
  }

  protected closePreview(): void {
    const opener = this.lastFocusedElement;
    this.lastFocusedElement = null;
    this.activeCitation.set(null);
    this.cdr.detectChanges();
    setTimeout(() => opener?.focus(), 0);
  }

  protected renderMarkdown(text: string): SafeHtml {
    return this.sanitizer.bypassSecurityTrustHtml(sanitizeMarkdownToHtml(text));
  }

  protected async send(): Promise<void> {
    const text = this.draft().trim();
    if (!text || this.isStreaming()) {
      return;
    }

    const gen = ++this.streamGeneration;
    this.draft.set('');
    this.liveAnnouncement.set('');
    this.messages.update((messages) => [
      ...messages,
      { role: 'user', text },
      { role: 'assistant', text: '', citations: [] },
    ]);
    this.isStreaming.set(true);
    const controller = new AbortController();
    this.abortController = controller;

    try {
      for await (const event of this.chatStream.stream(
        this.conversationId(),
        text,
        controller.signal,
        this.filter(),
      )) {
        if (gen !== this.streamGeneration) {
          return;
        }

        if (event.conversationId && !this.conversationId()) {
          this.conversationId.set(event.conversationId);
        }

        if (event.type === 'delta') {
          this.updateLastMessage((m) => ({ ...m, text: m.text + (event.content ?? '') }));
        } else if (event.type === 'tool_call' && event.toolCall) {
          const tc = event.toolCall;
          this.updateLastMessage((m) => ({
            ...m,
            toolCalls: [...(m.toolCalls ?? []), tc],
          }));
        } else if (event.type === 'approval_required' && event.approvalRequired) {
          const ar = event.approvalRequired;
          this.updateLastMessage((m) => ({
            ...m,
            approvalRequired: ar,
          }));
        } else if (event.type === 'citation' && event.citation) {
          const cit = event.citation;
          this.updateLastMessage((m) => ({
            ...m,
            citations: [...(m.citations ?? []), cit],
          }));
        } else if (event.type === 'error') {
          const errMsg = event.content || this.i18n.t('chat.errors.assistantError');
          this.markLastAsError(errMsg);
          this.liveAnnouncement.set(errMsg);
          break;
        } else if (event.type === 'done') {
          this.updateLastMessage((m) => ({
            ...m,
            renderedHtml: m.text ? this.renderMarkdown(m.text) : undefined,
          }));
          const last = this.messages()[this.messages().length - 1];
          if (last?.text) {
            this.liveAnnouncement.set(last.text);
          }
          this.refreshConversations();
          break;
        }
      }
    } catch (error) {
      if (gen !== this.streamGeneration) {
        return;
      }
      if (controller.signal.aborted) {
        this.updateLastMessage((m) => ({ ...m, stopped: true }));
      } else {
        const errText = this.describeError(error);
        this.markLastAsError(errText);
        this.liveAnnouncement.set(errText);
      }
    } finally {
      if (gen === this.streamGeneration) {
        this.abortController = null;
        this.isStreaming.set(false);
      }
    }
  }

  protected stop(): void {
    this.abortController?.abort();
  }

  private refreshConversations(): void {
    this.conversationService?.list().subscribe({
      next: (list) => {
        this.conversations.set(list);
        if (
          environment.demoMode &&
          !this.initialDemoSelectionDone &&
          !this.conversationId() &&
          this.messages().length === 0 &&
          list.length > 0
        ) {
          this.initialDemoSelectionDone = true;
          this.selectConversation(list[0].id);
        } else {
          this.initialDemoSelectionDone = true;
        }
      },
      error: () => undefined,
    });
  }

  private updateLastMessage(change: (message: ChatMessage) => ChatMessage): void {
    this.messages.update((messages) =>
      messages.length === 0 ? messages : [...messages.slice(0, -1), change(messages[messages.length - 1])],
    );
  }

  private markLastAsError(errorText: string): void {
    this.updateLastMessage((m) => ({ ...m, text: m.text ? `${m.text}\n\n${errorText}` : errorText, isError: true }));
  }

  private describeError(error: unknown): string {
    if (error instanceof ChatStreamHttpError) {
      return `${this.i18n.t('chat.errors.requestFailedPrefix')} ${error.status}): ${this.readProblem(error.status, error.body)}`;
    }
    if (error instanceof TypeError) {
      return this.i18n.t('chat.errors.unreachable');
    }
    const sessionExpiredMsg = this.i18n.t('chat.errors.sessionExpiredMidStream');
    if (error instanceof Error && error.message === sessionExpiredMsg) {
      return sessionExpiredMsg;
    }
    return this.i18n.t('chat.errors.streamGeneric');
  }

  // The API returns ProblemDetails; validation failures (400) carry the message under errors.message.
  private readProblem(status: number, body: string): string {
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
    return text ?? this.i18n.t('chat.errors.noDetails');
  }

  // Closing the mobile History view hides the focused control, so focus returns to its toggle.
  private closeHistory(): void {
    if (this.historyOpen()) {
      this.historyOpen.set(false);
      this.historyToggle()?.nativeElement.focus();
    }
  }
}
