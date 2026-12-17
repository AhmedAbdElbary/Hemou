import { HttpInterceptorFn } from '@angular/common/http';
import { EnvironmentProviders, Provider } from '@angular/core';
import { demoBackendInterceptor } from './demo-backend.interceptor';
import { DEMO_DEFAULT_GRAPH_NODE_ID, DEMO_USER } from './demo-data';
import { DEMO_RUNTIME, DemoRuntime } from './demo-runtime.token';
import { DemoStateService } from './demo-state.service';

export function getDemoInterceptors(): HttpInterceptorFn[] {
  return [demoBackendInterceptor];
}

export function getDemoProviders(): (Provider | EnvironmentProviders)[] {
  return [
    {
      provide: DEMO_RUNTIME,
      useFactory: (state: DemoStateService): DemoRuntime => ({
        user: DEMO_USER,
        defaultGraphNodeId: DEMO_DEFAULT_GRAPH_NODE_ID,
        streamChat: (conversationId, message, signal, filter) =>
          state.streamChat(conversationId, message, signal, filter),
        subscribeApprovalEvents: (listener) => state.subscribeApprovalEvents(listener),
      }),
      deps: [DemoStateService],
    },
  ];
}
