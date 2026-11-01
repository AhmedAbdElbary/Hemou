export class ChatStreamHttpError extends Error {
  constructor(
    readonly status: number,
    readonly body: string,
  ) {
    super(`Chat stream request failed with HTTP ${status}.`);
    this.name = 'ChatStreamHttpError';
  }
}
