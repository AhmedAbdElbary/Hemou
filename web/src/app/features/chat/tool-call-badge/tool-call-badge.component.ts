import { Component, inject, input } from '@angular/core';
import { ToolCallEventDto } from '../../../core/chat/chat-stream-event';
import { I18nService } from '../../../core/i18n/i18n.service';

@Component({
  selector: 'app-tool-call-badge',
  template: `
    <div class="tool-call-list" role="status">
      @for (tc of toolCalls(); track $index) {
        <div class="tool-call-badge" [class.failed]="tc.status === 'failed'">
          <span class="tool-name">{{ i18n.t('toolCall.prefix') }}: {{ tc.toolName }}</span>
          <span class="tool-status">{{ tc.status }}</span>
          <span class="tool-summary">{{ tc.summary }}</span>
        </div>
      }
    </div>
  `,
  styles: `
    .tool-call-list {
      display: flex;
      flex-wrap: wrap;
      gap: 0.5rem;
      margin: 0.4rem 0;
    }
    .tool-call-badge {
      display: inline-flex;
      align-items: center;
      gap: 0.4rem;
      padding: 0.25rem 0.6rem;
      border-radius: 999px;
      background: var(--tint);
      color: var(--accent);
      font-size: 0.8rem;
      border: 1px solid var(--line);
    }
    .tool-call-badge.failed {
      background: var(--danger-bg);
      color: var(--danger);
      border-color: var(--danger);
    }
    .tool-name {
      font-weight: 600;
    }
    .tool-status {
      font-size: 0.75rem;
      text-transform: uppercase;
      opacity: 0.85;
    }
  `,
})
export class ToolCallBadgeComponent {
  readonly toolCalls = input<ToolCallEventDto[]>([]);
  protected readonly i18n = inject(I18nService);
}
