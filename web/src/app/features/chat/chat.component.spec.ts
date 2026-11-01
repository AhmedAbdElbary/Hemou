import { ComponentFixture, TestBed } from '@angular/core/testing';
import { vi } from 'vitest';
import { ChatStreamEvent } from '../../core/chat/chat-stream-event';
import { ChatStreamService } from '../../core/chat/chat-stream.service';
import { ChatComponent } from './chat.component';

class PausingChatStreamService {
  signal?: AbortSignal;

  async *stream(_conversationId: string, _message: string, signal?: AbortSignal): AsyncIterable<ChatStreamEvent> {
    this.signal = signal;
    yield { type: 'delta', content: 'Partial answer' };
    await new Promise<never>((_, reject) =>
      signal?.addEventListener('abort', () => reject(new DOMException('Aborted', 'AbortError'))),
    );
  }
}

describe('ChatComponent', () => {
  let fixture: ComponentFixture<ChatComponent>;
  let service: PausingChatStreamService;

  const query = <T extends Element>(selector: string) => fixture.nativeElement.querySelector(selector) as T | null;

  beforeEach(async () => {
    service = new PausingChatStreamService();
    await TestBed.configureTestingModule({
      imports: [ChatComponent],
      providers: [{ provide: ChatStreamService, useValue: service }],
    }).compileComponents();

    fixture = TestBed.createComponent(ChatComponent);
    await fixture.whenStable();
  });

  it('stops the stream without showing an error', async () => {
    const textarea = query<HTMLTextAreaElement>('textarea')!;
    textarea.value = 'Hello';
    textarea.dispatchEvent(new Event('input'));
    await fixture.whenStable();
    query<HTMLButtonElement>('button.send')!.click();

    await vi.waitFor(async () => {
      await fixture.whenStable();
      expect(query('.message.assistant .text')?.textContent).toBe('Partial answer');
    });

    query<HTMLButtonElement>('button.stop')!.click();

    await vi.waitFor(async () => {
      await fixture.whenStable();
      expect(query('button.stop')).toBeNull();
    });
    expect(service.signal?.aborted).toBe(true);
    expect(query('.message.error')).toBeNull();
    expect(query('.message.assistant .text')?.textContent).toBe('Partial answer');
    expect(query('.message.assistant .stopped')?.textContent).toContain('(stopped)');
  });
});
