import { Injectable } from '@angular/core';
import type { Core, ElementDefinition, StylesheetJson } from 'cytoscape';
import { GraphImpactResultDto } from '../../core/graph/graph.models';

export interface ImpactGraphHandle {
  destroy(): void;
}

const GRAPH_STYLE: StylesheetJson = [
  {
    selector: 'node',
    style: {
      label: 'data(label)',
      'text-wrap': 'wrap',
      'text-valign': 'center',
      'text-max-width': '168px',
      'text-overflow-wrap': 'anywhere',
      'font-size': 14,
      'line-height': 1.4,
      shape: 'round-rectangle',
      'border-width': 2,
      width: 192,
      height: 60,
    },
  },
  { selector: 'node[?start]', style: { 'border-width': 4 } },
  { selector: '[provenance = "inferred"]', style: { 'border-style': 'dashed', 'line-style': 'dashed' } },
  { selector: '[provenance = "unresolved"]', style: { 'border-style': 'dotted', 'line-style': 'dotted', 'border-color': '#b45309' } },
  {
    selector: 'edge',
    style: {
      label: 'data(label)',
      'font-size': 12,
      'text-background-padding': '4px',
      'text-background-shape': 'roundrectangle',
      width: 2,
      'curve-style': 'bezier',
      'target-arrow-shape': 'triangle',
      'line-color': '#64748b',
      'target-arrow-color': '#64748b',
      'text-background-opacity': 1,
    },
  },
  { selector: 'edge[provenance = "unresolved"]', style: { 'line-color': '#b45309', 'target-arrow-color': '#b45309' } },
];

/** Renders the impact neighbourhood with Cytoscape.js, loaded lazily so it stays out of the initial bundle. */
@Injectable({
  providedIn: 'root',
})
export class ImpactGraphRenderer {
  async render(
    container: HTMLElement,
    result: GraphImpactResultDto,
    onEdgeSelected: (edgeId: string) => void,
  ): Promise<ImpactGraphHandle> {
    const { default: cytoscape } = await import('cytoscape');
    const elements: ElementDefinition[] = [
      ...result.nodes.map((n) => ({
        data: {
          id: n.id,
          label: `${n.displayName}\n${n.kind} · ${n.provenance}`,
          kind: n.kind,
          provenance: n.provenance,
          start: n.id === result.start.id,
        },
      })),
      ...result.edges.map((e) => ({
        data: {
          id: e.id,
          source: e.fromNodeId,
          target: e.toNodeId,
          label: `${e.kind} · ${e.provenance}`,
          provenance: e.provenance,
        },
      })),
    ];
    const graphStyle = (): StylesheetJson => {
      const theme = getComputedStyle(container);
      const token = (name: string) => theme.getPropertyValue(name).trim();
      return [
        { selector: 'node', style: {
          color: theme.color, 'background-color': token('--paper'), 'border-color': token('--accent'),
        } },
        ...GRAPH_STYLE,
        { selector: 'edge', style: { color: theme.color, 'text-background-color': token('--wash') } },
        { selector: 'node[kind = "Service"]', style: { 'background-color': token('--tint') } },
        { selector: 'node[?start]', style: { 'border-color': theme.color } },
      ];
    };
    const cy: Core = cytoscape({
      container,
      elements,
      style: graphStyle(),
      layout: { name: 'preset' },
    });
    // Measure wrapped labels before laying out ranks so arrows end outside the text.
    cy.nodes().forEach(node => {
      const label = node.boundingBox({ includeNodes: false, includeLabels: true });
      node.style('height', Math.max(60, label.h + 20));
    });
    cy.layout({
      name: 'breadthfirst',
      directed: true,
      padding: 16,
      spacingFactor: 1.6,
      nodeDimensionsIncludeLabels: true,
      transform: (_node, position) => ({ x: position.x, y: position.y * 0.42 }),
    }).run();
    cy.on('tap', 'edge', (evt) => onEdgeSelected(evt.target.id()));
    const themeObserver = new MutationObserver(() => cy.style(graphStyle()));
    themeObserver.observe(document.documentElement, { attributeFilter: ['data-theme'] });
    // Cytoscape resizes the canvas but leaves its origin at the old screen coordinates.
    let width = cy.width();
    let height = cy.height();
    let fittedZoom = cy.zoom();
    let fittedPan = { ...cy.pan() };
    cy.on('resize', () => {
      const nextWidth = cy.width();
      const nextHeight = cy.height();
      if (!nextWidth || !nextHeight || (nextWidth === width && nextHeight === height)) return;
      const pan = cy.pan();
      if (cy.zoom() === fittedZoom && pan.x === fittedPan.x && pan.y === fittedPan.y) {
        cy.fit(undefined, 16);
        fittedZoom = cy.zoom();
        fittedPan = { ...cy.pan() };
      } else {
        cy.panBy({ x: (nextWidth - width) / 2, y: (nextHeight - height) / 2 });
      }
      width = nextWidth;
      height = nextHeight;
    });
    return {
      destroy: () => {
        themeObserver.disconnect();
        cy.destroy();
      },
    };
  }
}
