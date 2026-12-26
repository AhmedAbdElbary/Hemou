import { InjectionToken } from '@angular/core';
import { ApprovalStatusChangedEvent } from '../approvals/approval.models';
import { HemouRole } from '../auth/auth.models';
import { ChatStreamEvent } from '../chat/chat-stream-event';
import { ChatFilterOptions } from '../chat/chat-stream.service';

export interface DemoRuntime {
  readonly user: {
    readonly subject: string;
    readonly displayName: string;
    readonly roles: readonly HemouRole[];
  };
  readonly defaultGraphNodeId: string;
  streamChat(
    conversationId: string,
    message: string,
    signal?: AbortSignal,
    filter?: ChatFilterOptions,
  ): AsyncIterable<ChatStreamEvent>;
  subscribeApprovalEvents(listener: (evt: ApprovalStatusChangedEvent) => void): () => void;
}

export const DEMO_RUNTIME = new InjectionToken<DemoRuntime>('DEMO_RUNTIME');
