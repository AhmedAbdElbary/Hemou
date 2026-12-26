import { HttpErrorResponse } from '@angular/common/http';
import {
  Component,
  DestroyRef,
  ElementRef,
  Injector,
  OnInit,
  afterNextRender,
  computed,
  inject,
  signal,
  viewChild,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { environment } from '../../../environments/environment';
import { DEMO_RUNTIME } from '../../core/demo/demo-runtime.token';
import { GraphApiService } from '../../core/graph/graph-api.service';
import {
  GraphDirection,
  GraphEdgeDto,
  GraphEdgeEvidenceDto,
  GraphEvidenceLocatorDto,
  GraphImpactResultDto,
  GraphNodeSummaryDto,
} from '../../core/graph/graph.models';
import { I18nService } from '../../core/i18n/i18n.service';
import { ImpactGraphHandle, ImpactGraphRenderer } from './impact-graph-renderer';

const DEFAULT_DEPTH = 2;
const SEARCH_LIMIT = 20;

@Component({
  selector: 'app-impact-explorer',
  imports: [RouterLink],
  templateUrl: './impact-explorer.component.html',
  styleUrl: './impact-explorer.component.css',
})
export class ImpactExplorerComponent implements OnInit {
  private readonly graphApi = inject(GraphApiService);
  private readonly renderer = inject(ImpactGraphRenderer);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly destroyRef = inject(DestroyRef);
  private readonly injector = inject(Injector);
  private readonly demoRuntime = inject(DEMO_RUNTIME, { optional: true });
  protected readonly i18n = inject(I18nService);

  private readonly graphCanvas = viewChild<ElementRef<HTMLElement>>('graphCanvas');
  private readonly drawerClose = viewChild<ElementRef<HTMLButtonElement>>('drawerClose');
  private graphHandle: ImpactGraphHandle | null = null;
  private renderGeneration = 0;
  private loadSeq = 0;

  protected readonly directions: GraphDirection[] = ['upstream', 'downstream', 'both'];

  protected readonly query = signal('');
  protected readonly searchResults = signal<GraphNodeSummaryDto[]>([]);
  protected readonly searching = signal(false);
  protected readonly searched = signal(false);
  protected readonly searchError = signal<string | null>(null);

  protected readonly maxDepth = signal<number | null>(null);
  protected readonly direction = signal<GraphDirection>(
    environment.demoMode && this.demoRuntime ? 'both' : 'upstream',
  );
  protected readonly depth = signal(DEFAULT_DEPTH);
  protected readonly sliderMax = computed(() => this.maxDepth() ?? Math.max(this.depth(), DEFAULT_DEPTH));

  protected readonly nodeId = signal<string | null>(null);
  protected readonly result = signal<GraphImpactResultDto | null>(null);
  protected readonly loading = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly graphUnavailable = signal(false);

  protected readonly evidenceEdge = signal<GraphEdgeDto | null>(null);
  protected readonly evidence = signal<GraphEdgeEvidenceDto | null>(null);
  protected readonly evidenceLoading = signal(false);
  protected readonly evidenceError = signal<string | null>(null);

  private readonly nodeNames = computed(() => new Map((this.result()?.nodes ?? []).map((n) => [n.id, n.displayName])));

  ngOnInit(): void {
    this.destroyRef.onDestroy(() => this.graphHandle?.destroy());
    this.graphApi.getLimits().subscribe({
      next: (limits) => {
        this.maxDepth.set(Math.max(1, limits.maxDepth));
        this.depth.set(this.clampDepth(this.depth()));
        this.watchRoute();
      },
      error: () => this.watchRoute(),
    });
  }

  protected onQueryInput(event: Event): void {
    this.query.set((event.target as HTMLInputElement).value);
  }

  protected search(event?: Event): void {
    event?.preventDefault();
    const q = this.query().trim();
    if (!q) {
      return;
    }
    this.searching.set(true);
    this.searchError.set(null);
    this.graphApi.searchNodes(q, SEARCH_LIMIT).subscribe({
      next: (nodes) => {
        this.searchResults.set(nodes);
        this.searched.set(true);
        this.searching.set(false);
      },
      error: () => {
        this.searchResults.set([]);
        this.searchError.set(this.i18n.t('impact.search.error'));
        this.searching.set(false);
      },
    });
  }

  protected selectNode(node: GraphNodeSummaryDto): void {
    if (this.nodeId() === node.id) {
      this.loadImpact();
      return;
    }
    void this.router.navigate(['/impact', node.id]);
  }

  protected setDirection(direction: GraphDirection): void {
    if (this.direction() === direction) {
      return;
    }
    this.direction.set(direction);
    this.loadImpact();
  }

  protected onDepthInput(event: Event): void {
    this.depth.set(this.clampDepth(Number((event.target as HTMLInputElement).value)));
  }

  protected onDepthChange(event: Event): void {
    this.onDepthInput(event);
    this.loadImpact();
  }

  protected refresh(): void {
    this.loadImpact();
  }

  protected nodeName(id: string): string {
    return this.nodeNames().get(id) ?? id;
  }

  protected openEvidence(edgeId: string): void {
    const edge = this.result()?.edges.find((e) => e.id === edgeId);
    if (!edge) {
      return;
    }
    this.evidenceEdge.set(edge);
    this.evidence.set(null);
    this.evidenceError.set(null);
    this.evidenceLoading.set(true);
    afterNextRender(() => this.drawerClose()?.nativeElement.focus(), { injector: this.injector });
    this.graphApi.getEdgeEvidence(edgeId).subscribe({
      next: (evidence) => {
        if (this.evidenceEdge()?.id === edgeId) {
          this.evidence.set(evidence);
          this.evidenceLoading.set(false);
        }
      },
      error: (err: unknown) => {
        if (this.evidenceEdge()?.id === edgeId) {
          this.evidenceError.set(this.i18n.t(this.isNotFound(err) ? 'impact.evidence.notFound' : 'impact.evidence.error'));
          this.evidenceLoading.set(false);
        }
      },
    });
  }

  protected closeEvidence(): void {
    this.evidenceEdge.set(null);
    this.evidence.set(null);
    this.evidenceError.set(null);
    this.evidenceLoading.set(false);
  }

  protected shortSha(sha: string): string {
    return sha.slice(0, 7);
  }

  protected percent(confidence: number): string {
    return `${Math.round(confidence * 100)}%`;
  }

  protected codeLink(locator: GraphEvidenceLocatorDto): string[] {
    return ['/code', locator.repository, locator.commitSha, ...locator.path.split('/').filter((s) => s.length > 0)];
  }

  protected lineQuery(locator: GraphEvidenceLocatorDto): { L: string } {
    return { L: `${locator.startLine}-${locator.endLine}` };
  }

  private watchRoute(): void {
    this.route.paramMap.pipe(takeUntilDestroyed(this.destroyRef)).subscribe((params) => {
      const paramNodeId = params.get('nodeId');
      this.nodeId.set(paramNodeId);
      this.closeEvidence();
      if (paramNodeId) {
        this.loadImpact();
      } else if (environment.demoMode && this.demoRuntime) {
        this.nodeId.set(this.demoRuntime.defaultGraphNodeId);
        this.loadImpact();
      } else {
        this.result.set(null);
        this.error.set(null);
        this.clearGraph();
      }
    });
  }

  private clampDepth(value: number): number {
    const max = this.maxDepth();
    const depth = Number.isFinite(value) ? Math.round(value) : 1;
    return Math.max(1, max === null ? depth : Math.min(depth, max));
  }

  private loadImpact(): void {
    const id = this.nodeId();
    if (!id) {
      return;
    }
    this.loading.set(true);
    this.error.set(null);
    this.closeEvidence();
    const seq = ++this.loadSeq;
    this.graphApi.getImpact(id, this.direction(), this.depth()).subscribe({
      next: (result) => {
        if (seq !== this.loadSeq) {
          return;
        }
        this.result.set(result);
        this.loading.set(false);
        afterNextRender(() => void this.renderGraph(result), { injector: this.injector });
      },
      error: (err: unknown) => {
        if (seq !== this.loadSeq) {
          return;
        }
        this.result.set(null);
        this.clearGraph();
        this.error.set(this.i18n.t(this.isNotFound(err) ? 'impact.errors.notFound' : 'impact.errors.generic'));
        this.loading.set(false);
      },
    });
  }

  private async renderGraph(result: GraphImpactResultDto): Promise<void> {
    this.clearGraph();
    const generation = this.renderGeneration;
    const container = this.graphCanvas()?.nativeElement;
    if (!container || result.nodes.length === 0) {
      return;
    }
    try {
      const handle = await this.renderer.render(container, result, (edgeId) => this.openEvidence(edgeId));
      if (generation !== this.renderGeneration) {
        handle.destroy();
        return;
      }
      this.graphHandle = handle;
      this.graphUnavailable.set(false);
    } catch {
      this.graphUnavailable.set(true);
    }
  }

  private clearGraph(): void {
    this.renderGeneration++;
    this.graphHandle?.destroy();
    this.graphHandle = null;
  }

  private isNotFound(err: unknown): boolean {
    return err instanceof HttpErrorResponse && err.status === 404;
  }
}
