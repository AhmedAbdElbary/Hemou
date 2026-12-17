import { Component, inject, input, output, signal } from '@angular/core';
import { ConversationSummaryDto } from '../../../core/chat/conversation.service';
import { I18nService } from '../../../core/i18n/i18n.service';

@Component({
  selector: 'app-conversation-sidebar',
  templateUrl: './conversation-sidebar.component.html',
  styleUrl: './conversation-sidebar.component.css',
})
export class ConversationSidebarComponent {
  protected readonly i18n = inject(I18nService);

  readonly conversations = input<ConversationSummaryDto[]>([]);
  readonly activeId = input<string>('');

  readonly newChat = output<void>();
  readonly selectConversation = output<string>();
  readonly renameConversation = output<{ id: string; title: string }>();
  readonly deleteConversation = output<string>();

  protected readonly editingId = signal<string | null>(null);
  protected readonly editTitle = signal('');

  protected startRename(conv: ConversationSummaryDto): void {
    this.editingId.set(conv.id);
    this.editTitle.set(conv.title);
  }

  protected onEditInput(event: Event): void {
    this.editTitle.set((event.target as HTMLInputElement).value);
  }

  protected saveRename(id: string): void {
    const title = this.editTitle().trim();
    if (!title) {
      return;
    }
    this.renameConversation.emit({ id, title });
    this.editingId.set(null);
  }

  protected cancelRename(): void {
    this.editingId.set(null);
  }
}
