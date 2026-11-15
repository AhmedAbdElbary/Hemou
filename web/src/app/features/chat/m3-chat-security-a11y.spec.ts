import { ComponentFixture, TestBed } from '@angular/core/testing';
import { of } from 'rxjs';
import { ChatStreamEvent } from '../../core/chat/chat-stream-event';
import { ChatStreamService } from '../../core/chat/chat-stream.service';
import { ConversationService } from '../../core/chat/conversation.service';
import { sanitizeMarkdownToHtml } from '../../core/security/markdown-sanitizer';
import { ChatComponent } from './chat.component';

class CitedFakeChatStreamService {
  lastConversationId: string | null = null;

  async *stream(conversationId: string, _message: string): AsyncIterable<ChatStreamEvent> {
    this.lastConversationId = conversationId;
    const assignedId = conversationId || '11111111-1111-1111-1111-111111111111';
    yield {
      type: 'delta',
      content: 'Weld spec requires 100% RT [1]. <script>alert(1)</script> <img src=x onerror="alert(2)"> [bad](javascript:alert(3))',
      conversationId: assignedId,
    };
    yield {
      type: 'citation',
      conversationId: assignedId,
      citation: {
        chunkId: '22222222-2222-2222-2222-222222222222',
        documentId: '33333333-3333-3333-3333-333333333333',
        title: 'Piping Spec SP-200',
        revision: 'C01',
        clause: '4.2',
        page: 3,
        quoteSnippet: '100% RT required.',
      },
    };
    yield { type: 'done', conversationId: assignedId };
  }
}

describe('M3 Chat Security, A11y & i18n', () => {
  it('strips <script>, onerror, and javascript: URLs from markdown', () => {
    const html = sanitizeMarkdownToHtml(
      'Hello <script>alert(1)</script><img src=x onerror="alert(2)"> [click](javascript:alert(3)) [ok](https://example.com)',
    );

    expect(html).not.toContain('<script');
    expect(html).not.toContain('onerror');
    expect(html).not.toContain('javascript:');
    expect(html).toContain('https://example.com');
  });

  it('renders ARIA live region, strips XSS in chat, sends empty conversationId first, and opens/closes preview via keyboard', async () => {
    const streamService = new CitedFakeChatStreamService();
    const convServiceMock = {
      list: () => of([]),
      get: () => of(),
      rename: () => of(void 0),
      delete: () => of(void 0),
      getDocumentPreview: () =>
        of({
          id: '33333333-3333-3333-3333-333333333333',
          title: 'Piping Spec SP-200',
          fileName: 'sp-200.md',
          contentType: 'text/markdown',
          previewKind: 'markdown' as const,
          textContent: '# Clause 4.2\n100% RT.<script>alert(99)</script>',
          supportsPdfRegionViewer: false,
        }),
      getDownloadUrl: (id: string) => `/api/knowledge/documents/${id}/download`,
    };

    await TestBed.configureTestingModule({
      imports: [ChatComponent],
      providers: [
        { provide: ChatStreamService, useValue: streamService },
        { provide: ConversationService, useValue: convServiceMock },
      ],
    }).compileComponents();

    const fixture: ComponentFixture<ChatComponent> = TestBed.createComponent(ChatComponent);
    await fixture.whenStable();

    const el = fixture.nativeElement as HTMLElement;
    const liveRegion = el.querySelector('[aria-live="polite"]');
    expect(liveRegion).not.toBeNull();

    const textarea = el.querySelector('textarea')!;
    textarea.value = 'What does SP-200 require?';
    textarea.dispatchEvent(new Event('input'));
    textarea.dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter' }));
    await fixture.whenStable();

    // G2: first turn sent empty conversationId
    expect(streamService.lastConversationId).toBe('');

    const html = el.querySelector('.markdown-body')?.innerHTML ?? '';
    expect(html).not.toContain('<script');
    expect(html).not.toContain('onerror');
    expect(html).not.toContain('javascript:');

    const chip = el.querySelector('.citation-chip') as HTMLButtonElement;
    expect(chip).not.toBeNull();
    chip.click();
    await fixture.whenStable();

    const drawer = el.querySelector('[role="dialog"]');
    expect(drawer).not.toBeNull();
    expect(drawer?.innerHTML).not.toContain('<script');

    drawer?.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape' }));
    await fixture.whenStable();
    expect(el.querySelector('[role="dialog"]')).toBeNull();
  });
});
