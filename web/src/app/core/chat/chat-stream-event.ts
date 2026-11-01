export interface ChatStreamEvent {
  type: 'delta' | 'done' | 'error';
  content?: string;
  modelId?: string;
}
