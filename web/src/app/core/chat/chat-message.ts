import { SafeHtml } from '@angular/platform-browser';
import { CitationEventDto, ToolCallEventDto } from './chat-stream-event';

export interface ChatMessage {
  role: 'user' | 'assistant';
  text: string;
  renderedHtml?: SafeHtml;
  citations?: CitationEventDto[];
  toolCalls?: ToolCallEventDto[];
  isError?: boolean;
  isRedacted?: boolean;
  stopped?: boolean;
}
