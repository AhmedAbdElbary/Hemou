import { Component, inject, input, output } from '@angular/core';
import { CitationEventDto } from '../../../core/chat/chat-stream-event';
import { I18nService } from '../../../core/i18n/i18n.service';
import { ProfileBadgeComponent } from '../profile-badge/profile-badge.component';

@Component({
  selector: 'app-citation-chips',
  imports: [ProfileBadgeComponent],
  templateUrl: './citation-chips.component.html',
  styleUrl: './citation-chips.component.css',
})
export class CitationChipsComponent {
  protected readonly i18n = inject(I18nService);

  readonly citations = input<CitationEventDto[]>([]);
  readonly citationNumbers = input<number[]>([]);
  readonly citationSelected = output<CitationEventDto>();

  protected formatLabel(c: CitationEventDto, index: number): string {
    const parts = [`[${this.citationNumbers()[index] ?? index + 1}]`, c.title];
    if (c.docNumber) {
      parts.push(c.docNumber);
    }
    if (c.revision) {
      parts.push(`${this.i18n.t('chat.citations.rev')} ${c.revision}`);
    }
    if (c.clause) {
      parts.push(c.clause);
    }
    if (c.page) {
      parts.push(`${this.i18n.t('chat.citations.page')}${c.page}`);
    }
    return parts.join(' · ');
  }
}
