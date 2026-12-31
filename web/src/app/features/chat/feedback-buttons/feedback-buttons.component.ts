import { CommonModule } from '@angular/common';
import { HttpClient } from '@angular/common/http';
import { Component, inject, input, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { environment } from '../../../../environments/environment';

@Component({
  selector: 'app-feedback-buttons',
  standalone: true,
  imports: [CommonModule, FormsModule],
  template: `
    @if (messageId()) {
      <div class="feedback-bar" data-testid="feedback-bar">
        <button
          type="button"
          class="fb-btn"
          [class.selected]="submittedRating() === 'ThumbsUp'"
          [disabled]="submitting()"
          (click)="submit('ThumbsUp')"
          aria-label="Thumbs up"
          data-testid="feedback-thumbs-up">
          Helpful
        </button>
        <button
          type="button"
          class="fb-btn"
          [class.selected]="submittedRating() === 'ThumbsDown'"
          [disabled]="submitting()"
          (click)="toggleDownReason()"
          aria-label="Thumbs down"
          data-testid="feedback-thumbs-down">
          Needs work
        </button>
        @if (showReasonPicker()) {
          <select [(ngModel)]="reasonTag" aria-label="Reason tag" data-testid="feedback-reason-select">
            <option value="inaccurate">Inaccurate</option>
            <option value="missing_citation">Missing citation</option>
            <option value="outdated">Outdated revision</option>
            <option value="other">Other</option>
          </select>
          <button type="button" class="fb-submit" [disabled]="submitting()" (click)="submit('ThumbsDown')" data-testid="feedback-submit-down">
            Send
          </button>
        }
        @if (submittedRating()) {
          <span class="fb-status" data-testid="feedback-status">Feedback saved</span>
        }
      </div>
    }
  `,
  styles: [`
    .feedback-bar { display: flex; flex-wrap: wrap; gap: 0.5rem; align-items: center; margin-top: 0.5rem; font-size: 0.8rem; }
    .fb-btn, .fb-submit { padding: 0.2rem 0.5rem; border: 1px solid var(--outline); border-radius: 8px; background: var(--paper); cursor: pointer; }
    .fb-btn.selected { background: var(--tint); border-color: var(--accent); font-weight: 600; }
    .fb-status { color: var(--success); }
  `],
})
export class FeedbackButtonsComponent {
  private readonly http = inject(HttpClient);

  readonly messageId = input<string | undefined>(undefined);
  protected readonly submitting = signal(false);
  protected readonly submittedRating = signal<'ThumbsUp' | 'ThumbsDown' | null>(null);
  protected readonly showReasonPicker = signal(false);
  protected reasonTag = 'inaccurate';

  protected toggleDownReason(): void {
    this.showReasonPicker.update((v) => !v);
  }

  protected submit(rating: 'ThumbsUp' | 'ThumbsDown'): void {
    const id = this.messageId();
    if (!id) return;

    this.submitting.set(true);
    this.http
      .post(`${environment.apiBaseUrl}/api/chat/messages/${id}/feedback`, {
        rating,
        reasonTag: rating === 'ThumbsDown' ? this.reasonTag : null,
      })
      .subscribe({
        next: () => {
          this.submittedRating.set(rating);
          this.showReasonPicker.set(false);
          this.submitting.set(false);
        },
        error: () => {
          this.submitting.set(false);
        },
      });
  }
}
