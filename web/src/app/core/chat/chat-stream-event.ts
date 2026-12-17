export interface CodeCitationDto {
  repositoryName: string;
  relativePath: string;
  commitSha: string;
  startLine: number;
  endLine: number;
  symbolName?: string | null;
  citation: string;
}

export type IndexProfile = 'docs' | 'code' | 'api_specs';

export interface ApiCitationDto {
  contractId: string;
  relativePath: string;
  commitSha?: string | null;
  operationIdentifier: string;
  operationKind: string;
  methodOrDirection?: string | null;
  pathOrTopic?: string | null;
  citation: string;
}

export interface CitationEventDto {
  chunkId: string;
  documentId: string;
  title: string;
  docNumber?: string | null;
  revision?: string | null;
  clause?: string | null;
  page?: number | null;
  bboxLeft?: number | null;
  bboxBottom?: number | null;
  bboxRight?: number | null;
  bboxTop?: number | null;
  quoteSnippet: string;
  code?: CodeCitationDto | null;
  indexProfile?: IndexProfile | null;
  api?: ApiCitationDto | null;
  graphSeedNodeId?: string | null;
}

export interface ToolCallEventDto {
  toolName: string;
  summary: string;
  status: string;
}

export interface ApprovalRequiredEventDto {
  approvalId: string;
  workflowRunId: string;
  toolName: string;
  targetResource: string;
  targetVersionETag?: string | null;
  beforeStateJson: string;
  afterStateJson: string;
  expiresAtUtc: string;
  status: string;
}

export interface ChatStreamEvent {
  type: 'delta' | 'citation' | 'tool_call' | 'approval_required' | 'done' | 'error';
  content?: string;
  modelId?: string;
  citation?: CitationEventDto;
  toolCall?: ToolCallEventDto;
  approvalRequired?: ApprovalRequiredEventDto;
  conversationId?: string;
}
