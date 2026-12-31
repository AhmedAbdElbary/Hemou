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
      'text-valign': 'bottom',
      'text-margin-y': 4,
      'font-size': 10,
      'background-color': '#e8e1c9',
      'border-width': 2,
      'border-color': '#246151',
      width: 28,
      height: 28,
    },
  },
  { selector: 'node[kind = "Service"]', style: { shape: 'round-rectangle', 'background-color': '#deeee6' } },
  { selector: 'node[kind = "EventMessage"], node[kind = "Schema"]', style: { shape: 'diamond' } },
  { selector: 'node[kind = "DataStore"]', style: { shape: 'barrel' } },
  { selector: 'node[?start]', style: { 'border-width': 4 } },
  { selector: '[provenance = "inferred"]', style: { 'border-style': 'dashed', 'line-style': 'dashed' } },
  { selector: '[provenance = "unresolved"]', style: { 'border-style': 'dotted', 'line-style': 'dotted', 'border-color': '#b45309' } },
  {
    selector: 'edge',
    style: {
      label: 'data(label)',
      'font-size': 8,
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
      return [
        ...GRAPH_STYLE,
        { selector: 'node, edge', style: {
          color: theme.color,
          'text-background-color': theme.getPropertyValue('--wash').trim(),
        } },
        { selector: 'node[?start]', style: { 'border-color': theme.color } },
      ];
    };
    const cy: Core = cytoscape({
      container,
      elements,
      style: graphStyle(),
      layout: { name: 'breadthfirst', directed: true, padding: 16, spacingFactor: 1.1 },
    });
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
