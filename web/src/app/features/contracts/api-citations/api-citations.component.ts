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

  protected readonly apiItems = computed(() =>
    this.citations()
      .filter((c): c is CitationEventDto & { api: ApiCitationDto } => Boolean(c.api))
      .map((c) => ({ chunkId: c.chunkId, api: c.api, citation: c })),
  );

  protected formatChipLabel(api: ApiCitationDto, index: number): string {
    const target = [api.methodOrDirection, api.pathOrTopic].filter((p) => Boolean(p)).join(' ');
    return `[${index + 1}] ${target || api.operationIdentifier} · ${api.relativePath}`;
  }
}
