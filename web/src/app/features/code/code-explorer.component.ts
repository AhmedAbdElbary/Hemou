import { Component, DestroyRef, OnInit, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { ActivatedRoute, Router } from '@angular/router';
import { CodeApiService } from '../../core/code/code-api.service';
import {
  CodeRepositoryDto,
  CodeSnapshotDto,
  CodeSymbolDto,
} from '../../core/code/code.models';
import { I18nService } from '../../core/i18n/i18n.service';

@Component({
  selector: 'app-code-explorer',
  templateUrl: './code-explorer.component.html',
  styleUrl: './code-explorer.component.css',
})
export class CodeExplorerComponent implements OnInit {
  private readonly codeApi = inject(CodeApiService);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly destroyRef = inject(DestroyRef);
  protected readonly i18n = inject(I18nService);

  protected readonly repositories = signal<CodeRepositoryDto[]>([]);
  protected readonly reposLoading = signal(false);
  protected readonly reposError = signal<string | null>(null);

  protected readonly query = signal('');
  protected readonly selectedRepo = signal('');
  protected readonly selectedLanguage = signal('');
  protected readonly selectedKind = signal('');

  protected readonly symbols = signal<CodeSymbolDto[]>([]);
  protected readonly symbolsLoading = signal(false);
  protected readonly symbolsError = signal<string | null>(null);
  protected readonly hasSearched = signal(false);

  protected readonly snapshot = signal<CodeSnapshotDto | null>(null);
  protected readonly snapshotLoading = signal(false);
  protected readonly snapshotError = signal<string | null>(null);
  protected readonly highlightStart = signal<number | null>(null);
  protected readonly highlightEnd = signal<number | null>(null);

  ngOnInit(): void {
    this.loadRepositories();

    this.route.paramMap.pipe(takeUntilDestroyed(this.destroyRef)).subscribe((params) => {
      const repo = params.get('repo');
      const commit = params.get('commit');
      const path = params.get('path');
      if (repo && commit && path) {
        this.selectedRepo.set(repo);
        this.loadSnapshot(repo, commit, path);
      } else {
        this.snapshot.set(null);
        this.snapshotError.set(null);
      }
    });

    this.route.queryParamMap.pipe(takeUntilDestroyed(this.destroyRef)).subscribe((queryParams) => {
      const range = queryParams.get('L');
      this.applyLineRange(range);
    });
  }

  protected onQueryInput(event: Event): void {
    this.query.set((event.target as HTMLInputElement).value);
  }

  protected onRepoChange(event: Event): void {
    this.selectedRepo.set((event.target as HTMLSelectElement).value);
    this.searchSymbols();
  }

  protected onLanguageChange(event: Event): void {
    this.selectedLanguage.set((event.target as HTMLSelectElement).value);
    this.searchSymbols();
  }

  protected onKindChange(event: Event): void {
    this.selectedKind.set((event.target as HTMLSelectElement).value);
    this.searchSymbols();
  }

  protected selectRepository(repoName: string): void {
    this.selectedRepo.set(this.selectedRepo() === repoName ? '' : repoName);
    this.searchSymbols();
  }

  protected searchSymbols(event?: Event): void {
    event?.preventDefault();
    this.symbolsLoading.set(true);
    this.symbolsError.set(null);
    this.hasSearched.set(true);

    this.codeApi
      .searchSymbols({
        q: this.query().trim() || undefined,
        repo: this.selectedRepo() || undefined,
        language: this.selectedLanguage() || undefined,
        kind: this.selectedKind() || undefined,
      })
      .subscribe({
        next: (results) => {
          this.symbols.set(results);
          this.symbolsLoading.set(false);
        },
        error: () => {
          this.symbolsError.set(this.i18n.t('code.search.error'));
          this.symbolsLoading.set(false);
        },
      });
  }

  protected openSymbolPreview(symbol: CodeSymbolDto): void {
    const pathSegments = symbol.relativePath.split('/').filter((s) => s.length > 0);
    void this.router.navigate(['/code', symbol.repositoryName, symbol.commitSha, ...pathSegments], {
      queryParams: { L: `${symbol.startLine}-${symbol.endLine}` },
    });
  }

  protected isLineHighlighted(lineNumber: number): boolean {
    const start = this.highlightStart();
    const end = this.highlightEnd();
    if (start === null) {
      return false;
    }
    const effectiveEnd = end ?? start;
    return lineNumber >= start && lineNumber <= effectiveEnd;
  }

  protected shortSha(sha: string | null | undefined): string {
    return sha ? sha.slice(0, 7) : '—';
  }

  private loadRepositories(): void {
    this.reposLoading.set(true);
    this.reposError.set(null);
    this.codeApi.listRepositories().subscribe({
      next: (repos) => {
        this.repositories.set(repos);
        this.reposLoading.set(false);
      },
      error: () => {
        this.reposError.set(this.i18n.t('code.repos.error'));
        this.reposLoading.set(false);
      },
    });
  }

  private loadSnapshot(repo: string, commit: string, path: string): void {
    this.snapshotLoading.set(true);
    this.snapshotError.set(null);
    this.codeApi.getSnapshot(repo, commit, path).subscribe({
      next: (snap) => {
        this.snapshot.set(snap);
        this.snapshotLoading.set(false);
      },
      error: () => {
        this.snapshot.set(null);
        this.snapshotError.set(this.i18n.t('code.preview.notAvailable'));
        this.snapshotLoading.set(false);
      },
    });
  }

  private applyLineRange(rangeParam: string | null): void {
    if (!rangeParam) {
      this.highlightStart.set(null);
      this.highlightEnd.set(null);
      return;
    }
    const match = /^L?(\d+)(?:-L?(\d+))?$/i.exec(rangeParam.trim());
    if (!match) {
      this.highlightStart.set(null);
      this.highlightEnd.set(null);
      return;
    }
    const start = Number.parseInt(match[1], 10);
    const end = match[2] ? Number.parseInt(match[2], 10) : start;
    this.highlightStart.set(start);
    this.highlightEnd.set(end >= start ? end : start);
  }
}
