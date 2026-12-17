export type GraphNodeKind = 'Service' | 'Endpoint' | 'Channel' | 'EventMessage' | 'Schema' | 'DataStore';

export type GraphProvenance = 'declared' | 'inferred' | 'unresolved';

export type GraphDirection = 'upstream' | 'downstream' | 'both';

export type GraphTruncationReason = 'depth' | 'nodes' | 'edges' | 'timeout';

export interface GraphLimitsDto {
  maxDepth: number;
  maxNodes: number;
  maxEdges: number;
}

export interface GraphNodeSummaryDto {
  id: string;
  canonicalKey: string;
  kind: GraphNodeKind;
  displayName: string;
  provenance: GraphProvenance;
  confidence: number;
}

export interface GraphNodeDto extends GraphNodeSummaryDto {
  hop: number;
}

export interface GraphEvidenceLocatorDto {
  repository: string;
  path: string;
  commitSha: string;
  startLine: number;
  endLine: number;
}

export interface GraphEdgeDto {
  id: string;
  fromNodeId: string;
  toNodeId: string;
  kind: string;
  protocol: string;
  provenance: GraphProvenance;
  confidence: number;
  evidence: GraphEvidenceLocatorDto;
}

export interface GraphImpactResultDto {
  start: GraphNodeDto;
  direction: GraphDirection;
  requestedDepth: number;
  appliedDepth: number;
  maxDepth: number;
  nodes: GraphNodeDto[];
  edges: GraphEdgeDto[];
  truncated: boolean;
  truncationReason: GraphTruncationReason | null;
}

export interface GraphEdgeEvidenceDto {
  edge: GraphEdgeDto;
  snippet: string | null;
  stale: boolean;
}
