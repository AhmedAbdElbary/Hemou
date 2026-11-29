import { Component, inject, input, output } from '@angular/core';
import { ChatFilterOptions, ChatMode } from '../../../core/chat/chat-stream.service';
import { I18nService } from '../../../core/i18n/i18n.service';

@Component({
  selector: 'app-chat-filter-bar',
  templateUrl: './chat-filter-bar.component.html',
  styleUrl: './chat-filter-bar.component.css',
})
export class ChatFilterBarComponent {
  protected readonly i18n = inject(I18nService);

  readonly filter = input<ChatFilterOptions>({});
  readonly filterChange = output<ChatFilterOptions>();

  protected currentMode(): ChatMode {
    return this.filter().mode ?? 'docs';
  }

  protected onModeChange(mode: ChatMode): void {
    this.filterChange.emit({ ...this.filter(), mode });
  }

  protected onTypeChange(event: Event): void {
    const value = (event.target as HTMLSelectElement).value;
    this.filterChange.emit({ ...this.filter(), documentType: value || null });
  }

  protected onSourceInput(event: Event): void {
    const value = (event.target as HTMLInputElement).value;
    this.filterChange.emit({ ...this.filter(), source: value || null });
  }

  protected onSupersededChange(event: Event): void {
    const checked = (event.target as HTMLInputElement).checked;
    this.filterChange.emit({ ...this.filter(), includeSuperseded: checked });
  }
}
