import { describe, expect, it } from 'vitest';
import { ApprovalSseFrameParser } from './approval-realtime.service';

describe('ApprovalSseFrameParser', () => {
  it('parses id, event, and data across chunk boundaries and ignores comments', () => {
    const parser = new ApprovalSseFrameParser();

    expect(parser.push(': connected\n\n')).toEqual([]);

    const part1 = parser.push('id: evt-1\nevent: approval_status_changed\ndata: {"approvalId":');
    expect(part1).toEqual([]);

    const part2 = parser.push('"a-1","status":"Executed"}\n\n');
    expect(part2).toEqual([
      {
        id: 'evt-1',
        event: 'approval_status_changed',
        data: '{"approvalId":"a-1","status":"Executed"}',
      },
    ]);
  });

  it('handles CRLF separators', () => {
    const parser = new ApprovalSseFrameParser();
    const frames = parser.push('id: evt-2\r\nevent: approval_status_changed\r\ndata: {"status":"Pending"}\r\n\r\n');
    expect(frames).toHaveLength(1);
    expect(frames[0].id).toBe('evt-2');
    expect(frames[0].event).toBe('approval_status_changed');
  });
});
