import { HttpErrorResponse } from '@angular/common/http';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { of, Subject, throwError } from 'rxjs';
import { vi } from 'vitest';
import { GraphApiService } from '../../core/graph/graph-api.service';
import { GraphImpactResultDto } from '../../core/graph/graph.models';
import { ImpactExplorerComponent } from './impact-explorer.component';
import { ImpactGraphRenderer } from './impact-graph-renderer';

const START_ID = 'n-orderplaced';
const EDGE_ID = 'e-1';
const FULL_SHA = 'a1b2c3d4e5f60718293a4b5c6d7e8f9012345678';

function impactFixture(overrides: Partial<GraphImpactResultDto> = {}): GraphImpactResultDto {
  const start = {
    id: START_ID,
    canonicalKey: 'event:OrderPlaced',
    kind: 'EventMessage' as const,
    displayName: 'OrderPlaced',
    provenance: 'declared' as const,
    confidence: 1,
    hop: 0,
  };
  return {
    start,
    direction: 'upstream',
    requestedDepth: 2,
    appliedDepth: 2,
    maxDepth: 3,
    nodes: [
      start,
      { id: 'n-order', canonicalKey: 'service:order-service', kind: 'Service', displayName: 'order-service', provenance: 'declared', confidence: 1, hop: 1 },
      { id: 'n-billing', canonicalKey: 'service:billing-service', kind: 'Service', displayName: 'billing-service', provenance: 'inferred', confidence: 0.6, hop: 1 },
    ],
    edges: [
      {
        id: EDGE_ID,
        fromNodeId: 'n-order',
        toNodeId: START_ID,
        kind: 'Publishes',
        protocol: 'kafka',
        provenance: 'unresolved',
        confidence: 0.4,
        evidence: { repository: 'order-service', path: 'src/Orders/Publisher.cs', commitSha: FULL_SHA, startLine: 10, endLine: 14 },
      },
    ],
    truncated: false,
    truncationReason: null,
    ...overrides,
  };
}

describe('ImpactExplorerComponent', () => {
  let api: {
    getLimits: ReturnType<typeof vi.fn>;
    searchNodes: ReturnType<typeof vi.fn>;
    getImpact: ReturnType<typeof vi.fn>;
    getEdgeEvidence: ReturnType<typeof vi.fn>;
  };
  let renderer: { render: ReturnType<typeof vi.fn> };

  beforeEach(async () => {
    api = {
      getLimits: vi.fn().mockReturnValue(of({ maxDepth: 3, maxNodes: 200, maxEdges: 400 })),
      searchNodes: vi.fn().mockReturnValue(of([impactFixture().start])),
      getImpact: vi.fn().mockReturnValue(of(impactFixture())),
      getEdgeEvidence: vi.fn(),
    };
    renderer = { render: vi.fn().mockResolvedValue({ destroy: vi.fn() }) };

    await TestBed.configureTestingModule({
      providers: [
        provideRouter([
          { path: 'impact', component: ImpactExplorerComponent },
          { path: 'impact/:nodeId', component: ImpactExplorerComponent },
        ]),
        { provide: GraphApiService, useValue: api },
        { provide: ImpactGraphRenderer, useValue: renderer },
      ],
    }).compileComponents();
  });

  async function open(url: string): Promise<{ harness: RouterTestingHarness; root: HTMLElement }> {
    const harness = await RouterTestingHarness.create();
    await harness.navigateByUrl(url, ImpactExplorerComponent);
    harness.detectChanges();
    return { harness, root: harness.routeNativeElement! };
  }

  it('shows the framing copy and clamps the depth slider to the server maximum', async () => {
    api.getLimits.mockReturnValue(of({ maxDepth: 1, maxNodes: 200, maxEdges: 400 }));
    const { root } = await open('/impact');

    expect(root.querySelector('[data-testid="impact-framing"]')?.textContent).toContain(
      'potentially affected services within the indexed snapshot visible to you',
    );
    expect(root.textContent).not.toMatch(/exact breakage|will break/i);
    const slider = root.querySelector('[data-testid="depth-slider"]') as HTMLInputElement;
    expect(slider.max).toBe('1');
    expect(root.querySelector('[data-testid="depth-value"]')?.textContent).toBe('1');
  });

  it('searches nodes and navigates to the selected node', async () => {
    const { harness, root } = await open('/impact');
    const input = root.querySelector('input[type="search"]') as HTMLInputElement;
    input.value = 'OrderPlaced';
    input.dispatchEvent(new Event('input'));
    root.querySelector('form')!.dispatchEvent(new Event('submit'));
    harness.detectChanges();

    expect(api.searchNodes).toHaveBeenCalledWith('OrderPlaced', 20);
    (root.querySelector(`[data-node-id="${START_ID}"]`) as HTMLButtonElement).click();
    await harness.fixture.whenStable();
    harness.detectChanges();

    expect(api.getImpact).toHaveBeenCalledWith(START_ID, 'upstream', 2);
    const nodesTable = harness.routeNativeElement!.querySelector('[data-testid="impact-nodes"]')!;
    expect(nodesTable.textContent).toContain('billing-service');
  });

  it('reloads on direction and depth changes, clamping depth and showing the applied depth', async () => {
    const { harness, root } = await open(`/impact/${START_ID}`);
    (root.querySelector('[data-testid="direction-both"]') as HTMLButtonElement).click();
    harness.detectChanges();
    expect(api.getImpact).toHaveBeenLastCalledWith(START_ID, 'both', 2);

    const slider = root.querySelector('[data-testid="depth-slider"]') as HTMLInputElement;
    slider.value = '3';
    slider.dispatchEvent(new Event('change'));
    harness.detectChanges();
    expect(api.getImpact).toHaveBeenLastCalledWith(START_ID, 'both', 3);
    expect(root.querySelector('[data-testid="applied-depth"]')?.textContent).toContain('Applied depth: 2');
  });

  it('renders provenance badges with text labels and the graph via the renderer', async () => {
    const { harness, root } = await open(`/impact/${START_ID}`);
    await harness.fixture.whenStable();

    const badges = Array.from(root.querySelectorAll('.prov-badge')).map((b) => `${b.getAttribute('data-provenance')}:${b.textContent?.trim()}`);
    expect(badges).toEqual(expect.arrayContaining(['declared:Declared', 'inferred:Inferred', 'unresolved:Unresolved']));
    expect(root.querySelector('[data-testid="impact-nodes"]')?.textContent).toContain('Event message');
    expect(renderer.render).toHaveBeenCalled();
    expect(root.querySelector('[data-testid="truncation-banner"]')).toBeNull();
  });

  it('shows a truncation banner with the reason', async () => {
    api.getImpact.mockReturnValue(of(impactFixture({ truncated: true, truncationReason: 'nodes' })));
    const { root } = await open(`/impact/${START_ID}`);

    expect(root.querySelector('[data-testid="truncation-banner"]')?.textContent).toContain('the node limit was reached');
  });

  it('keeps the accessible tables when the graph renderer fails', async () => {
    renderer.render.mockRejectedValue(new Error('no canvas'));
    const { harness, root } = await open(`/impact/${START_ID}`);
    await harness.fixture.whenStable();
    harness.detectChanges();

    expect(root.textContent).toContain('The graph view is unavailable');
    expect(root.querySelector('[data-testid="impact-edges"]')).not.toBeNull();
  });

  it('shows a non-leaking message when the node is not found or not visible', async () => {
    api.getImpact.mockReturnValue(throwError(() => new HttpErrorResponse({ status: 404 })));
    const { root } = await open(`/impact/${START_ID}`);

    expect(root.querySelector('[data-testid="impact-error"]')?.textContent).toContain('Node not found or not visible to you.');
  });

  it('shows a generic error for other failures', async () => {
    api.getImpact.mockReturnValue(throwError(() => new HttpErrorResponse({ status: 500 })));
    const { root } = await open(`/impact/${START_ID}`);

    expect(root.querySelector('[data-testid="impact-error"]')?.textContent).toContain('Could not load impact results');
  });

  it('opens the evidence drawer with commit-pinned details, snippet as text, and a stale warning', async () => {
    api.getEdgeEvidence.mockReturnValue(
      of({ edge: impactFixture().edges[0], snippet: '<img src=x onerror=alert(1)>', stale: true }),
    );
    const { harness, root } = await open(`/impact/${START_ID}`);
    (root.querySelector(`[data-edge-id="${EDGE_ID}"] button`) as HTMLButtonElement).click();
    harness.detectChanges();

    expect(api.getEdgeEvidence).toHaveBeenCalledWith(EDGE_ID);
    const drawer = root.querySelector('[data-testid="evidence-drawer"]')!;
    const commit = drawer.querySelector('[data-testid="evidence-commit"]')!;
    expect(commit.textContent).toBe('a1b2c3d');
    expect(commit.getAttribute('title')).toBe(FULL_SHA);
    expect(drawer.querySelector('[data-testid="evidence-lines"]')?.textContent).toBe('L10-L14');
    const snippet = drawer.querySelector('[data-testid="evidence-snippet"]')!;
    expect(snippet.textContent).toBe('<img src=x onerror=alert(1)>');
    expect(snippet.querySelector('img')).toBeNull();
    expect(drawer.querySelector('[data-testid="evidence-stale"]')).not.toBeNull();
    expect(drawer.querySelector('a')?.getAttribute('href')).toBe(
      `/code/order-service/${FULL_SHA}/src/Orders/Publisher.cs?L=10-14`,
    );
  });

  it('ignores a stale response that resolves after a newer request', async () => {
    const older = new Subject<GraphImpactResultDto>();
    const newer = new Subject<GraphImpactResultDto>();
    api.getImpact.mockReturnValueOnce(older).mockReturnValueOnce(newer);
    const { harness, root } = await open(`/impact/${START_ID}`);
    (root.querySelector('[data-testid="direction-both"]') as HTMLButtonElement).click();
    harness.detectChanges();

    const newerResult = impactFixture({ direction: 'both', appliedDepth: 2 });
    newer.next({ ...newerResult, nodes: [newerResult.start, { ...newerResult.nodes[1], displayName: 'newer-service' }] });
    newer.complete();
    older.next({ ...impactFixture(), nodes: [impactFixture().start, { ...impactFixture().nodes[1], displayName: 'older-service' }] });
    older.complete();
    harness.detectChanges();

    const nodesTable = root.querySelector('[data-testid="impact-nodes"]')!;
    expect(nodesTable.textContent).toContain('newer-service');
    expect(nodesTable.textContent).not.toContain('older-service');
    expect(root.querySelector('[data-testid="impact-error"]')).toBeNull();
  });

  it('ignores a stale error that arrives after a newer request', async () => {
    const older = new Subject<GraphImpactResultDto>();
    api.getImpact.mockReturnValueOnce(older).mockReturnValueOnce(of(impactFixture({ direction: 'both' })));
    const { harness, root } = await open(`/impact/${START_ID}`);
    (root.querySelector('[data-testid="direction-both"]') as HTMLButtonElement).click();
    harness.detectChanges();

    older.error(new HttpErrorResponse({ status: 500 }));
    harness.detectChanges();

    expect(root.querySelector('[data-testid="impact-error"]')).toBeNull();
    expect(root.querySelector('[data-testid="impact-nodes"]')?.textContent).toContain('billing-service');
  });

  it('shows a non-leaking message when edge evidence is not visible', async () => {
    api.getEdgeEvidence.mockReturnValue(throwError(() => new HttpErrorResponse({ status: 404 })));
    const { harness, root } = await open(`/impact/${START_ID}`);
    (root.querySelector(`[data-edge-id="${EDGE_ID}"] button`) as HTMLButtonElement).click();
    harness.detectChanges();

    expect(root.querySelector('[data-testid="evidence-drawer"]')?.textContent).toContain('Evidence not found or not visible to you.');
    expect(root.querySelector('[data-testid="evidence-stale"]')).toBeNull();
  });
});
