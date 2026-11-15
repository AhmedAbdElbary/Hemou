import { CitationEventDto } from './chat-stream-event';

export interface ChatMessage {
  role: 'user' | 'assistant';
  text: string;
  citations?: CitationEventDto[];
  isError?: boolean;
  isRedacted?: boolean;
  stopped?: boolean;
}
