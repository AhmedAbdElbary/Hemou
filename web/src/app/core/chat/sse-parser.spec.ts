import { SseParser } from './sse-parser';

describe('SseParser', () => {
  it('parses a frame split across two chunks', () => {
    const parser = new SseParser();

    expect(parser.push('event: delta\ndata: {"type":"del')).toEqual([]);
    expect(parser.push('ta","content":"Hi"}\n\n')).toEqual([{ type: 'delta', content: 'Hi' }]);
  });

  it('parses two frames in one chunk', () => {
    const parser = new SseParser();

    const events = parser.push(
      'event: delta\ndata: {"type":"delta","content":"A"}\n\nevent: done\ndata: {"type":"done","modelId":"m"}\n\n',
    );

    expect(events).toEqual([
      { type: 'delta', content: 'A' },
      { type: 'done', modelId: 'm' },
    ]);
  });

  it('handles \\r\\n line endings, including a \\r\\n split across chunks', () => {
    const parser = new SseParser();

    expect(parser.push('data: {"type":"delta","content":"A"}\r')).toEqual([]);
    expect(parser.push('\n\r\ndata: {"type":"done"}\r\n\r\n')).toEqual([
      { type: 'delta', content: 'A' },
      { type: 'done' },
    ]);
  });

  it('joins multiple data lines with \\n and ignores comments', () => {
    const parser = new SseParser();

    const events = parser.push(': keep-alive\ndata: {"type":"delta",\ndata: "content":"x"}\n\n');

    expect(events).toEqual([{ type: 'delta', content: 'x' }]);
  });

  it('skips malformed JSON frames and keeps parsing', () => {
    const parser = new SseParser();

    const events = parser.push('data: {not json\n\ndata: {"type":"done"}\n\n');

    expect(events).toEqual([{ type: 'done' }]);
  });
});
