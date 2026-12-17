import { SafeHtml } from '@angular/platform-browser';
import { ApprovalRequiredEventDto, CitationEventDto, ToolCallEventDto } from './chat-stream-event';

export interface ChatMessage {
  id?: string;
  role: 'user' | 'assistant';
  text: string;
  renderedHtml?: SafeHtml;
  citations?: CitationEventDto[];
  toolCalls?: ToolCallEventDto[];
  approvalRequired?: ApprovalRequiredEventDto;
  isError?: boolean;
  isRedacted?: boolean;
  stopped?: boolean;
}
