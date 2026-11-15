import { SafeHtml } from '@angular/platform-browser';
import { CitationEventDto } from './chat-stream-event';

export interface ChatMessage {
  role: 'user' | 'assistant';
  text: string;
  renderedHtml?: SafeHtml;
  citations?: CitationEventDto[];
  isError?: boolean;
  isRedacted?: boolean;
  stopped?: boolean;
}
