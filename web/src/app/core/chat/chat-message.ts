export interface ChatMessage {
  role: 'user' | 'assistant';
  text: string;
  isError?: boolean;
  stopped?: boolean;
}
