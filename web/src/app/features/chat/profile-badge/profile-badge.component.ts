import { Component, computed, inject, input } from '@angular/core';
import { CitationEventDto, IndexProfile } from '../../../core/chat/chat-stream-event';
import { I18nService } from '../../../core/i18n/i18n.service';

const LABEL_KEYS: Record<IndexProfile, string> = {
  docs: 'chat.citations.profiles.docs',
  code: 'chat.citations.profiles.code',
  api_specs: 'chat.citations.profiles.apiSpecs',
};

/** Infers the answering index profile; pre-M9 citations without `indexProfile` fall back to their payload shape. */
export function resolveIndexProfile(citation: CitationEventDto): IndexProfile {
  if (citation.indexProfile && citation.indexProfile in LABEL_KEYS) {
    return citation.indexProfile;
  }
  if (citation.api) {
    return 'api_specs';
  }
  return citation.code ? 'code' : 'docs';
}

@Component({
  selector: 'app-profile-badge',
  template: `<span class="profile-badge" [attr.data-profile]="profile()" data-testid="profile-badge">{{ label() }}</span>`,
  styles: `
    .profile-badge {
      display: inline-block;
      margin-right: 0.3rem;
      padding: 0 0.35rem;
      border-radius: 4px;
      font-size: 0.68rem;
      font-weight: 700;
      text-transform: uppercase;
      letter-spacing: 0.02em;
      background: var(--tint);
      color: var(--accent);
    }
    .profile-badge[data-profile='code'] {
      background: light-dark(#e1e7ef, #303c4d);
      color: light-dark(#34455d, #c5d6ed);
    }
    .profile-badge[data-profile='api_specs'] {
      background: var(--warning-bg);
      color: var(--warning);
    }
  `,
})
export class ProfileBadgeComponent {
  private readonly i18n = inject(I18nService);

  readonly citation = input.required<CitationEventDto>();

  protected readonly profile = computed(() => resolveIndexProfile(this.citation()));
  protected readonly label = computed(() => this.i18n.t(LABEL_KEYS[this.profile()]));
}
