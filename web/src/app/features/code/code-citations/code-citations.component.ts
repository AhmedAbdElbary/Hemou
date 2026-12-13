import { Component, inject, input } from '@angular/core';
import { RouterLink } from '@angular/router';
import { CitationEventDto, CodeCitationDto } from '../../../core/chat/chat-stream-event';
import { I18nService } from '../../../core/i18n/i18n.service';
import { ProfileBadgeComponent } from '../../chat/profile-badge/profile-badge.component';

@Component({
  selector: 'app-code-citations',
  imports: [RouterLink, ProfileBadgeComponent],
  templateUrl: './code-citations.component.html',
  styleUrl: './code-citations.component.css',
})
export class CodeCitationsComponent {
  protected readonly i18n = inject(I18nService);

  readonly citations = input<CitationEventDto[]>([]);

  protected codeItems(): { chunkId: string; code: CodeCitationDto; citation: CitationEventDto }[] {
    return this.citations()
      .filter((c): c is CitationEventDto & { code: CodeCitationDto } => Boolean(c.code))
      .map((c) => ({ chunkId: c.chunkId, code: c.code, citation: c }));
  }

  protected formatChipLabel(code: CodeCitationDto, index: number): string {
    const shortCommit = code.commitSha.slice(0, 7);
    const range = `L${code.startLine}-L${code.endLine}`;
    const symbolSuffix = code.symbolName ? ` (${code.symbolName})` : '';
    return `[${index + 1}] ${code.repositoryName} · ${code.relativePath}:${range} · ${shortCommit}${symbolSuffix}`;
  }

  protected formatCanonicalCitation(code: CodeCitationDto): string {
    return code.citation || `${code.repositoryName}/${code.relativePath}:L${code.startLine}-L${code.endLine}@${code.commitSha}`;
  }

  protected previewCommands(code: CodeCitationDto): string[] {
    const segments = code.relativePath.split('/').filter((segment) => segment.length > 0);
    return ['/code', code.repositoryName, code.commitSha, ...segments];
  }

  protected lineRangeQuery(code: CodeCitationDto): { L: string } {
    return { L: `${code.startLine}-${code.endLine}` };
  }
}
