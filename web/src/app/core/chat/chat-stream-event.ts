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
}

export interface ToolCallEventDto {
  toolName: string;
  summary: string;
  status: string;
}

export interface ChatStreamEvent {
  type: 'delta' | 'citation' | 'tool_call' | 'done' | 'error';
  content?: string;
  modelId?: string;
  citation?: CitationEventDto;
  toolCall?: ToolCallEventDto;
  conversationId?: string;
}
