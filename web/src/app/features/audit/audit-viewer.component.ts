import { CommonModule } from '@angular/common';
import { Component, inject, OnInit, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { AuditEntryDto, AuditService, AuditVerificationDto } from '../../core/audit/audit.service';

@Component({
  selector: 'app-audit-viewer',
  standalone: true,
  imports: [CommonModule, FormsModule],
  template: `
    <section class="workspace">
      <header class="page-heading">
        <div>
          <h1>Audit Log</h1>
          <p>Tamper-evident record of actions, linked by a hash chain.</p>
        </div>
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

      <form class="surface filters" (ngSubmit)="load()">
        <input type="text" [(ngModel)]="actor" name="actor" placeholder="Actor principal" aria-label="Actor principal" data-testid="audit-filter-actor" />
        <input type="text" [(ngModel)]="actionType" name="actionType" placeholder="Action type" aria-label="Action type" data-testid="audit-filter-action" />
        <input type="text" [(ngModel)]="tool" name="tool" placeholder="Tool name" aria-label="Tool name" data-testid="audit-filter-tool" />
        <button type="submit" class="btn primary" data-testid="audit-filter-apply">Filter</button>
        <button type="button" class="btn" (click)="verifyChain()" data-testid="audit-verify-btn">Verify Chain</button>
        <button type="button" class="btn" (click)="downloadExport('csv')" data-testid="audit-export-csv">Export CSV</button>
        <button type="button" class="btn" (click)="downloadExport('json')" data-testid="audit-export-json">Export JSON</button>
      </form>

      @if (loading()) {
        <p>Loading audit entries...</p>
      } @else {
        <div class="surface table-scroll" tabindex="0" role="region" aria-label="Audit entries">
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
        </div>
      }
    </section>
  `,
  styles: [`
    .chain-badge { padding: 6px 12px; border-radius: 999px; font-size: 0.82rem; font-weight: 700; }
    .chain-badge.valid { background: var(--success-bg); color: var(--success); }
    .chain-badge.expired { background: var(--warning-bg); color: var(--warning); }
    .chain-badge.broken { background: var(--danger-bg); color: var(--danger); }
    .filters { display: flex; flex-wrap: wrap; gap: 12px; padding: var(--panel-pad); margin-bottom: var(--section-gap); }
    .filters input { flex: 1 1 170px; min-width: 0; }
    td { min-width: 100px; overflow-wrap: anywhere; }
    .hash-cell { font-family: ui-monospace, monospace; white-space: nowrap; }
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
