import DOMPurify from 'dompurify';
import { marked } from 'marked';

export function sanitizeMarkdownToHtml(markdown: string): string {
  if (!markdown) {
    return '';
  }

  const rawHtml = marked.parse(markdown, { async: false, gfm: true, breaks: true });
  return DOMPurify.sanitize(rawHtml, {
    ALLOWED_TAGS: [
      'p', 'br', 'strong', 'em', 'code', 'pre', 'blockquote',
      'ul', 'ol', 'li', 'h1', 'h2', 'h3', 'h4', 'table',
      'thead', 'tbody', 'tr', 'th', 'td', 'a', 'hr',
    ],
    ALLOWED_ATTR: ['href', 'title'],
    ALLOW_DATA_ATTR: false,
    FORBID_TAGS: ['script', 'style', 'iframe', 'object', 'embed', 'form', 'input', 'svg'],
    FORBID_ATTR: ['onerror', 'onload', 'onclick', 'onmouseover', 'onfocus', 'style'],
    ALLOWED_URI_REGEXP: /^https?:\/\//i,
  }).trim();
}
