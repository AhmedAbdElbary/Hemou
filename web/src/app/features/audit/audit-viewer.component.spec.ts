import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { describe, expect, it } from 'vitest';
import { AuditViewerComponent } from './audit-viewer.component';

describe('AuditViewerComponent', () => {
  it('loads audit entries and displays expired-payload chain status badge', () => {
    TestBed.configureTestingModule({
      imports: [AuditViewerComponent],
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });

    const fixture = TestBed.createComponent(AuditViewerComponent);
    fixture.detectChanges();

    const httpMock = TestBed.inject(HttpTestingController);

    const listReq = httpMock.expectOne((r) => r.url.endsWith('/api/audit'));
    listReq.flush([
      {
        sequenceNumber: 1,
        id: 'e-1',
        occurredAtUtc: '2026-12-01T00:00:00Z',
        actorPrincipal: 'user:admin',
        actionType: 'ChatTurnCompleted',
        correlationId: 'corr-1',
        resourceId: 'conversation:1',
        payloadDigest: 'a'.repeat(64),
        prevHash: '0'.repeat(64),
        entryHash: 'b'.repeat(64),
        chainVersion: 1,
      },
    ]);

    const verifyReq = httpMock.expectOne((r) => r.url.endsWith('/api/audit/verify'));
    verifyReq.flush({
      status: 'ValidPayloadExpired',
      message: 'chain valid; payload expired/unavailable',
      checkedEntries: 2,
      missingPayloads: 1,
    });

    fixture.detectChanges();
    const badge = fixture.nativeElement.querySelector('[data-testid="audit-chain-badge"]') as HTMLElement;
    expect(badge.textContent).toContain('chain valid; payload expired/unavailable');
    expect(fixture.nativeElement.querySelectorAll('tbody tr').length).toBe(1);
    httpMock.verify();
  });
});
