import { Component, computed, inject, input, output, signal } from '@angular/core';
import { ChatFilterOptions, ChatScope, normalizeScopes } from '../../../core/chat/chat-stream.service';
import { I18nService } from '../../../core/i18n/i18n.service';

@Component({
  selector: 'app-chat-filter-bar',
  templateUrl: './chat-filter-bar.component.html',
  styleUrl: './chat-filter-bar.component.css',
})
export class ChatFilterBarComponent {
  protected readonly i18n = inject(I18nService);

  protected readonly scopeOptions: { scope: ChatScope; labelKey: string }[] = [
    { scope: 'auto', labelKey: 'chat.filters.scopeAuto' },
    { scope: 'docs', labelKey: 'chat.filters.scopeDocs' },
    { scope: 'code', labelKey: 'chat.filters.scopeCode' },
    { scope: 'api_specs', labelKey: 'chat.filters.scopeApiSpecs' },
  ];

  readonly filter = input<ChatFilterOptions>({});
  readonly filterChange = output<ChatFilterOptions>();
  protected readonly expanded = signal(false);
  protected readonly activeCount = computed(() => {
    const { documentType, source, includeSuperseded } = this.filter();
    return [documentType, source, includeSuperseded].filter(Boolean).length;
  });

  protected isScopeSelected(scope: ChatScope): boolean {
    return normalizeScopes(this.filter().scopes).includes(scope);
  }

  protected onScopeToggle(scope: ChatScope): void {
    let next: ChatScope[];
    if (scope === 'auto') {
      next = ['auto'];
    } else {
      const current = normalizeScopes(this.filter().scopes).filter((s) => s !== 'auto');
      next = normalizeScopes(current.includes(scope) ? current.filter((s) => s !== scope) : [...current, scope]);
    }
    this.filterChange.emit({ ...this.filter(), scopes: next });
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
