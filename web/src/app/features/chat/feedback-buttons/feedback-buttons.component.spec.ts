import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { describe, expect, it } from 'vitest';
import { FeedbackButtonsComponent } from './feedback-buttons.component';

describe('FeedbackButtonsComponent', () => {
  it('submits ThumbsUp feedback for assistant message', () => {
    TestBed.configureTestingModule({
      imports: [FeedbackButtonsComponent],
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });

    const fixture = TestBed.createComponent(FeedbackButtonsComponent);
    fixture.componentRef.setInput('messageId', 'msg-123');
    fixture.detectChanges();

    const httpMock = TestBed.inject(HttpTestingController);
    const upBtn = fixture.nativeElement.querySelector('[data-testid="feedback-thumbs-up"]') as HTMLButtonElement;
    upBtn.click();

    const req = httpMock.expectOne((r) => r.url.endsWith('/api/chat/messages/msg-123/feedback'));
    expect(req.request.method).toBe('POST');
    expect(req.request.body).toEqual({ rating: 'ThumbsUp', reasonTag: null });
    req.flush({ messageId: 'msg-123', rating: 'ThumbsUp' });

    fixture.detectChanges();
    const status = fixture.nativeElement.querySelector('[data-testid="feedback-status"]') as HTMLElement;
    expect(status.textContent).toContain('Feedback saved');
    httpMock.verify();
  });
});
