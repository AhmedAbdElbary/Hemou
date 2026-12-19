import { Component, computed, inject, input } from '@angular/core';
import { RouterLink } from '@angular/router';
import { ApiCitationDto, CitationEventDto } from '../../../core/chat/chat-stream-event';
import { I18nService } from '../../../core/i18n/i18n.service';
import { ProfileBadgeComponent } from '../../chat/profile-badge/profile-badge.component';

@Component({
  selector: 'app-api-citations',
  imports: [RouterLink, ProfileBadgeComponent],
  templateUrl: './api-citations.component.html',
  styleUrl: './api-citations.component.css',
})
export class ApiCitationsComponent {
  protected readonly i18n = inject(I18nService);

  readonly citations = input<CitationEventDto[]>([]);
  readonly citationNumbers = input<number[]>([]);

  protected readonly apiItems = computed(() =>
    this.citations()
      .map((c, i) => ({ citation: c, number: this.citationNumbers()[i] ?? i + 1 }))
      .filter((x): x is { citation: CitationEventDto & { api: ApiCitationDto }; number: number } => Boolean(x.citation.api))
      .map((x) => ({ chunkId: x.citation.chunkId, api: x.citation.api, citation: x.citation, number: x.number })),
  );

  protected formatChipLabel(api: ApiCitationDto, number: number): string {
    const target = [api.methodOrDirection, api.pathOrTopic].filter((p) => Boolean(p)).join(' ');
    return `[${number}] ${target || api.operationIdentifier} · ${api.relativePath}`;
  }
}
