import { CommonModule } from '@angular/common';
import { Component, inject, OnInit, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { AuditEntryDto, AuditService, AuditVerificationDto } from '../../core/audit/audit.service';

@Component({
  selector: 'app-audit-viewer',
  standalone: true,
  imports: [CommonModule, FormsModule],
  template: `
    <section class="audit-page">
      <header class="audit-header">
        <h1>Audit Log</h1>
        @if (verification()) {
          <span
            class="chain-badge"
            [class.valid]="verification()!.status === 'Valid'"
            [class.expired]="verification()!.status === 'ValidPayloadExpired'"
            [class.broken]="verification()!.status === 'Broken'"
            data-testid="audit-chain-badge">
            {{ verification()!.message }} ({{ verification()!.checkedEntries }} entries)
          </span>
        }
      </header>

      <form class="filters" (ngSubmit)="load()">
        <input type="text" [(ngModel)]="actor" name="actor" placeholder="Actor principal" data-testid="audit-filter-actor" />
        <input type="text" [(ngModel)]="actionType" name="actionType" placeholder="Action type" data-testid="audit-filter-action" />
        <input type="text" [(ngModel)]="tool" name="tool" placeholder="Tool name" data-testid="audit-filter-tool" />
        <button type="submit" data-testid="audit-filter-apply">Filter</button>
        <button type="button" (click)="verifyChain()" data-testid="audit-verify-btn">Verify Chain</button>
        <button type="button" (click)="downloadExport('csv')" data-testid="audit-export-csv">Export CSV</button>
        <button type="button" (click)="downloadExport('json')" data-testid="audit-export-json">Export JSON</button>
      </form>

      @if (loading()) {
        <p>Loading audit entries...</p>
      } @else {
        <table class="audit-table" data-testid="audit-table">
          <thead>
            <tr>
              <th>Seq</th>
              <th>Occurred At</th>
              <th>Actor</th>
              <th>Action</th>
              <th>Resource</th>
              <th>Entry Hash</th>
            </tr>
          </thead>
          <tbody>
            @for (entry of entries(); track entry.id) {
              <tr>
                <td>{{ entry.sequenceNumber }}</td>
                <td>{{ entry.occurredAtUtc }}</td>
                <td>{{ entry.actorPrincipal }}</td>
                <td>{{ entry.actionType }}</td>
                <td>{{ entry.resourceId }}</td>
                <td class="hash-cell">{{ entry.entryHash | slice:0:12 }}...</td>
              </tr>
            }
          </tbody>
        </table>
      }
    </section>
  `,
  styles: [`
    .audit-page { padding: 1.5rem; }
    .audit-header { display: flex; align-items: center; gap: 1rem; margin-bottom: 1rem; }
    .chain-badge { padding: 0.25rem 0.6rem; border-radius: 4px; font-size: 0.85rem; font-weight: 600; }
    .chain-badge.valid { background: #dcfce7; color: #166534; }
    .chain-badge.expired { background: #fef9c3; color: #854d0e; }
    .chain-badge.broken { background: #fee2e2; color: #991b1b; }
    .filters { display: flex; flex-wrap: wrap; gap: 0.5rem; margin-bottom: 1rem; }
    .audit-table { width: 100%; border-collapse: collapse; font-size: 0.9rem; }
    .audit-table th, .audit-table td { border-bottom: 1px solid #e2e8f0; padding: 0.5rem; text-align: left; }
    .hash-cell { font-family: monospace; }
  `],
})
export class AuditViewerComponent implements OnInit {
  private readonly auditService = inject(AuditService);

  protected readonly entries = signal<AuditEntryDto[]>([]);
  protected readonly verification = signal<AuditVerificationDto | null>(null);
  protected readonly loading = signal(false);

  protected actor = '';
  protected actionType = '';
  protected tool = '';

  ngOnInit(): void {
    this.load();
    this.verifyChain();
  }

  protected load(): void {
    this.loading.set(true);
    this.auditService
      .list({
        actor: this.actor || undefined,
        actionType: this.actionType || undefined,
        tool: this.tool || undefined,
      })
      .subscribe({
        next: (rows) => {
          this.entries.set(rows);
          this.loading.set(false);
        },
        error: () => this.loading.set(false),
      });
  }

  protected verifyChain(): void {
    this.auditService.verify().subscribe({
      next: (res) => this.verification.set(res),
    });
  }

  protected downloadExport(format: 'csv' | 'json'): void {
    this.auditService
      .export(format, {
        actor: this.actor || undefined,
        actionType: this.actionType || undefined,
        tool: this.tool || undefined,
      })
      .subscribe((blob) => {
        const url = URL.createObjectURL(blob);
        const a = document.createElement('a');
        a.href = url;
        a.download = `audit-export.${format}`;
        a.click();
        URL.revokeObjectURL(url);
      });
  }
}
