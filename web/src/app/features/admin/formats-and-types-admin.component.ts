import { CommonModule } from '@angular/common';
import { Component, inject, OnInit, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { AdminApiService } from './admin-api.service';
import {
  AdminDocumentTypeDto,
  AdminFormatDto,
  AdminTemplateDto,
  ClassifierRuleDto,
  DocumentFieldSchemaDto,
  extractAdminApiError,
  FORBIDDEN_METADATA_KEYS,
  TemplateZoneDto,
} from './admin.models';

@Component({
  selector: 'app-formats-and-types-admin',
  standalone: true,
  imports: [CommonModule, FormsModule],
  template: `
    <section class="admin-section">
      @if (error()) {
        <p class="error-banner" role="alert" data-testid="formats-types-error">{{ error() }}</p>
      }
      @if (statusMessage()) {
        <p class="success-banner" role="status" data-testid="formats-types-status">{{ statusMessage() }}</p>
      }

      <div class="sub-block">
        <h2>File Formats</h2>
        <form class="admin-form" (ngSubmit)="saveFormat()" data-testid="format-form">
          <div class="form-row">
            <label>
              Format Name
              <input type="text" [(ngModel)]="formatName" name="formatName" required data-testid="format-name-input" />
            </label>
            <label>
              Extensions (comma-separated, e.g. .dxf)
              <input type="text" [(ngModel)]="formatExtensionsText" name="formatExtensions" required data-testid="format-extensions-input" />
            </label>
            <label>
              MIME Types (comma-separated)
              <input type="text" [(ngModel)]="formatMimeTypesText" name="formatMimeTypes" required data-testid="format-mimes-input" />
            </label>
            <label>
              Parser Name
              <input type="text" [(ngModel)]="formatParserName" name="formatParserName" data-testid="format-parser-input" />
            </label>
            <label>
              Max Bytes
              <input type="number" [(ngModel)]="formatMaxBytes" name="formatMaxBytes" min="1" data-testid="format-maxbytes-input" />
            </label>
            <label class="checkbox-label">
              <input type="checkbox" [(ngModel)]="formatEnabled" name="formatEnabled" data-testid="format-enabled-input" />
              Enabled
            </label>
          </div>
          <button type="submit" [disabled]="savingFormat()" data-testid="format-save-btn">
            {{ savingFormat() ? 'Saving...' : 'Save Format' }}
          </button>
        </form>

        <table class="admin-table" data-testid="formats-table">
          <thead>
            <tr>
              <th>Name</th>
              <th>Extensions</th>
              <th>MIME Types</th>
              <th>Parser</th>
              <th>Max Bytes</th>
              <th>Enabled</th>
              <th>Actions</th>
            </tr>
          </thead>
          <tbody>
            @for (fmt of formats(); track fmt.name) {
              <tr>
                <td>{{ fmt.name }}</td>
                <td>{{ fmt.extensions.join(', ') }}</td>
                <td>{{ fmt.mimeTypes.join(', ') }}</td>
                <td>{{ fmt.parserName || '-' }}</td>
                <td>{{ fmt.maxBytes ?? '-' }}</td>
                <td>{{ fmt.enabled ? 'Yes' : 'No' }}</td>
                <td><button type="button" (click)="editFormat(fmt)">Edit</button></td>
              </tr>
            }
          </tbody>
        </table>
      </div>

      <div class="sub-block">
        <h2>Document Types & Field Schemas</h2>
        <form class="admin-form" (ngSubmit)="saveDocumentType()" data-testid="doctype-form">
          <div class="form-row">
            <label>
              Type Name (<= 64)
              <input type="text" [(ngModel)]="docTypeName" name="docTypeName" maxlength="64" required data-testid="doctype-name-input" />
            </label>
            <label>
              Description
              <input type="text" [(ngModel)]="docTypeDescription" name="docTypeDescription" data-testid="doctype-desc-input" />
            </label>
            <label>
              Classifier Pattern
              <input type="text" [(ngModel)]="classifierPattern" name="classifierPattern" placeholder="TEMPLATE:ISO-A3-STD" data-testid="doctype-rule-pattern-input" />
            </label>
            <label>
              Classifier Weight
              <input type="number" [(ngModel)]="classifierWeight" name="classifierWeight" step="0.1" data-testid="doctype-rule-weight-input" />
            </label>
          </div>
          <div class="form-row">
            <label>
              Field Name
              <input type="text" [(ngModel)]="fieldName" name="fieldName" placeholder="drawing_number" data-testid="doctype-field-name-input" />
            </label>
            <label>
              Data Type
              <select [(ngModel)]="fieldDataType" name="fieldDataType" data-testid="doctype-field-type-input">
                <option value="String">String</option>
                <option value="Number">Number</option>
                <option value="Date">Date</option>
                <option value="Boolean">Boolean</option>
              </select>
            </label>
            <label>
              Validation Regex
              <input type="text" [(ngModel)]="fieldRegex" name="fieldRegex" placeholder="^[A-Z0-9-]+$" data-testid="doctype-field-regex-input" />
            </label>
            <label class="checkbox-label">
              <input type="checkbox" [(ngModel)]="fieldRequired" name="fieldRequired" data-testid="doctype-field-required-input" />
              Required
            </label>
            <label class="checkbox-label">
              <input type="checkbox" [(ngModel)]="fieldPersonalData" name="fieldPersonalData" data-testid="doctype-field-pii-input" />
              Personal Data (PII)
            </label>
          </div>
          <button type="submit" [disabled]="savingDocType()" data-testid="doctype-save-btn">
            {{ savingDocType() ? 'Saving...' : 'Save Document Type' }}
          </button>
        </form>

        <table class="admin-table" data-testid="doctypes-table">
          <thead>
            <tr>
              <th>Name</th>
              <th>Description</th>
              <th>Rules</th>
              <th>Fields</th>
              <th>Actions</th>
            </tr>
          </thead>
          <tbody>
            @for (dt of documentTypes(); track dt.name) {
              <tr>
                <td>{{ dt.name }}</td>
                <td>{{ dt.description || '-' }}</td>
                <td>{{ dt.classifierRules.length }}</td>
                <td>{{ formatFieldsSummary(dt.fields) }}</td>
                <td><button type="button" (click)="editDocumentType(dt)">Edit</button></td>
              </tr>
            }
          </tbody>
        </table>
      </div>

      <div class="sub-block">
        <h2>Extraction / Title-Block Templates</h2>
        <form class="admin-form" (ngSubmit)="saveTemplate()" data-testid="template-form">
          <div class="form-row">
            <label>
              Template ID
              <input type="text" [(ngModel)]="templateId" name="templateId" required data-testid="template-id-input" />
            </label>
            <label>
              Document Type
              <input type="text" [(ngModel)]="templateDocType" name="templateDocType" required data-testid="template-doctype-input" />
            </label>
            <label>
              Signature Rules (comma-separated)
              <input type="text" [(ngModel)]="templateSignaturesText" name="templateSignatures" required data-testid="template-signatures-input" />
            </label>
          </div>
          <div class="form-row">
            <label>
              Zone Field Name
              <input type="text" [(ngModel)]="zoneFieldName" name="zoneFieldName" required data-testid="template-zone-field-input" />
            </label>
            <label>
              Left [0..1]
              <input type="number" [(ngModel)]="zoneLeft" name="zoneLeft" step="0.01" min="0" max="1" data-testid="template-zone-left-input" />
            </label>
            <label>
              Bottom [0..1]
              <input type="number" [(ngModel)]="zoneBottom" name="zoneBottom" step="0.01" min="0" max="1" data-testid="template-zone-bottom-input" />
            </label>
            <label>
              Right [0..1]
              <input type="number" [(ngModel)]="zoneRight" name="zoneRight" step="0.01" min="0" max="1" data-testid="template-zone-right-input" />
            </label>
            <label>
              Top [0..1]
              <input type="number" [(ngModel)]="zoneTop" name="zoneTop" step="0.01" min="0" max="1" data-testid="template-zone-top-input" />
            </label>
          </div>
          <button type="submit" [disabled]="savingTemplate()" data-testid="template-save-btn">
            {{ savingTemplate() ? 'Saving...' : 'Save Template' }}
          </button>
        </form>

        <table class="admin-table" data-testid="templates-table">
          <thead>
            <tr>
              <th>ID</th>
              <th>Document Type</th>
              <th>Signatures</th>
              <th>Zones</th>
              <th>Actions</th>
            </tr>
          </thead>
          <tbody>
            @for (tpl of templates(); track tpl.id) {
              <tr>
                <td>{{ tpl.id }}</td>
                <td>{{ tpl.documentType }}</td>
                <td>{{ tpl.signatureRules.join(', ') }}</td>
                <td>{{ tpl.zones.length }}</td>
                <td><button type="button" (click)="editTemplate(tpl)">Edit</button></td>
              </tr>
            }
          </tbody>
        </table>
      </div>
    </section>
  `,
  styles: [`
    .admin-section { display: flex; flex-direction: column; gap: 1.5rem; }
    .sub-block { display: flex; flex-direction: column; gap: 0.75rem; }
    .admin-form { border: 1px solid #e2e8f0; border-radius: 6px; padding: 1rem; background: #f8fafc; }
    .form-row { display: grid; grid-template-columns: repeat(auto-fit, minmax(160px, 1fr)); gap: 0.75rem; margin-bottom: 0.75rem; }
    .form-row label { display: flex; flex-direction: column; gap: 0.25rem; font-size: 0.85rem; font-weight: 500; }
    .checkbox-label { flex-direction: row !important; align-items: center; align-self: end; }
    .admin-table { width: 100%; border-collapse: collapse; font-size: 0.9rem; }
    .admin-table th, .admin-table td { border-bottom: 1px solid #e2e8f0; padding: 0.5rem; text-align: left; }
    .error-banner { padding: 0.5rem 0.75rem; background: #fee2e2; color: #991b1b; border-radius: 4px; }
    .success-banner { padding: 0.5rem 0.75rem; background: #dcfce7; color: #166534; border-radius: 4px; }
  `],
})
export class FormatsAndTypesAdminComponent implements OnInit {
  private readonly adminApi = inject(AdminApiService);

  protected readonly formats = signal<AdminFormatDto[]>([]);
  protected readonly documentTypes = signal<AdminDocumentTypeDto[]>([]);
  protected readonly templates = signal<AdminTemplateDto[]>([]);
  protected readonly error = signal<string | null>(null);
  protected readonly statusMessage = signal<string | null>(null);

  protected readonly savingFormat = signal(false);
  protected readonly savingDocType = signal(false);
  protected readonly savingTemplate = signal(false);

  // Format form state
  protected formatName = '';
  protected formatExtensionsText = '';
  protected formatMimeTypesText = '';
  protected formatParserName = 'PlainText';
  protected formatMaxBytes: number | null = 20971520;
  protected formatEnabled = true;

  // Document type form state
  protected docTypeName = '';
  protected docTypeDescription = '';
  protected classifierPattern = '';
  protected classifierWeight = 1.0;
  protected fieldName = '';
  protected fieldDataType = 'String';
  protected fieldRegex = '';
  protected fieldRequired = false;
  protected fieldPersonalData = false;
  private existingFields: DocumentFieldSchemaDto[] = [];
  private existingRules: ClassifierRuleDto[] = [];

  // Template form state
  protected templateId = '';
  protected templateDocType = '';
  protected templateSignaturesText = '';
  protected zoneFieldName = '';
  protected zoneLeft = 0.1;
  protected zoneBottom = 0.1;
  protected zoneRight = 0.5;
  protected zoneTop = 0.3;

  ngOnInit(): void {
    this.loadAll();
  }

  protected loadAll(): void {
    this.adminApi.listFormats().subscribe({
      next: (items) => this.formats.set(items),
      error: (err) => this.error.set(extractAdminApiError(err, 'Failed to load formats.')),
    });
    this.adminApi.listDocumentTypes().subscribe({
      next: (items) => this.documentTypes.set(items),
      error: (err) => this.error.set(extractAdminApiError(err, 'Failed to load document types.')),
    });
    this.adminApi.listTemplates().subscribe({
      next: (items) => this.templates.set(items),
      error: (err) => this.error.set(extractAdminApiError(err, 'Failed to load templates.')),
    });
  }

  protected formatFieldsSummary(fields: DocumentFieldSchemaDto[]): string {
    return fields.map((f) => f.name).join(', ') || '-';
  }

  protected editFormat(fmt: AdminFormatDto): void {
    this.formatName = fmt.name;
    this.formatExtensionsText = fmt.extensions.join(', ');
    this.formatMimeTypesText = fmt.mimeTypes.join(', ');
    this.formatParserName = fmt.parserName ?? '';
    this.formatMaxBytes = fmt.maxBytes ?? null;
    this.formatEnabled = fmt.enabled;
  }

  protected saveFormat(): void {
    this.error.set(null);
    this.statusMessage.set(null);

    const name = this.formatName.trim();
    const extensions = this.splitList(this.formatExtensionsText);
    const mimeTypes = this.splitList(this.formatMimeTypesText);

    if (!name) {
      this.error.set('Format name is required.');
      return;
    }
    if (extensions.length === 0 || extensions.some((e) => !e.startsWith('.'))) {
      this.error.set('Each extension must be non-empty and start with ".".');
      return;
    }
    if (mimeTypes.length === 0) {
      this.error.set('At least one MIME type is required.');
      return;
    }
    if (this.formatMaxBytes !== null && this.formatMaxBytes <= 0) {
      this.error.set('maxBytes must be greater than 0.');
      return;
    }
    if (this.formatEnabled && !this.formatParserName.trim()) {
      this.error.set('Parser name is required when format is enabled.');
      return;
    }

    this.savingFormat.set(true);
    this.adminApi
      .upsertFormat(name, {
        extensions,
        mimeTypes,
        enabled: this.formatEnabled,
        maxBytes: this.formatMaxBytes,
        parserName: this.formatParserName.trim() || null,
      })
      .subscribe({
        next: (saved) => {
          this.formats.update((list) => this.upsertItem(list, saved, (x) => x.name === saved.name));
          this.statusMessage.set(`Saved format "${saved.name}".`);
          this.savingFormat.set(false);
        },
        error: (err) => {
          this.error.set(extractAdminApiError(err, 'Failed to save format.'));
          this.savingFormat.set(false);
        },
      });
  }

  protected editDocumentType(dt: AdminDocumentTypeDto): void {
    this.docTypeName = dt.name;
    this.docTypeDescription = dt.description ?? '';
    this.existingRules = [...dt.classifierRules];
    this.existingFields = [...dt.fields];
    const firstRule = dt.classifierRules[0];
    this.classifierPattern = firstRule?.pattern ?? '';
    this.classifierWeight = firstRule?.weight ?? 1.0;
    const firstField = dt.fields[0];
    this.fieldName = firstField?.name ?? '';
    this.fieldDataType = firstField?.dataType ?? 'String';
    this.fieldRegex = firstField?.validationRegex ?? '';
    this.fieldRequired = firstField?.required ?? false;
    this.fieldPersonalData = firstField?.isPersonalData ?? false;
  }

  protected saveDocumentType(): void {
    this.error.set(null);
    this.statusMessage.set(null);

    const name = this.docTypeName.trim();
    if (!name || name.length > 64) {
      this.error.set('Document type name must be 1-64 characters.');
      return;
    }

    const rules: ClassifierRuleDto[] = this.classifierPattern.trim()
      ? [{ pattern: this.classifierPattern.trim(), weight: Number(this.classifierWeight) || 1.0 }]
      : this.existingRules;

    const fields: DocumentFieldSchemaDto[] = [...this.existingFields];
    const trimmedField = this.fieldName.trim();
    if (trimmedField) {
      if (FORBIDDEN_METADATA_KEYS.has(trimmedField.toLowerCase())) {
        this.error.set(`Field name "${trimmedField}" is forbidden.`);
        return;
      }
      if (this.fieldRegex.length > 0) {
        try {
          new RegExp(this.fieldRegex);
        } catch {
          this.error.set('Validation regex is not a valid regular expression.');
          return;
        }
      }
      const existingIdx = fields.findIndex((f) => f.name === trimmedField);
      const existingField = existingIdx >= 0 ? fields[existingIdx] : undefined;
      const nextField: DocumentFieldSchemaDto = {
        name: trimmedField,
        dataType: this.fieldDataType,
        required: this.fieldRequired,
        validationRegex: this.fieldRegex.length > 0 ? this.fieldRegex : null,
        isPersonalData: this.fieldPersonalData,
        normalizerKey: existingField?.normalizerKey ?? null,
        validatorKey: existingField?.validatorKey ?? null,
      };
      if (existingIdx >= 0) {
        fields[existingIdx] = nextField;
      } else {
        fields.push(nextField);
      }
    }

    const seen = new Set<string>();
    for (const f of fields) {
      const key = f.name.toLowerCase();
      if (FORBIDDEN_METADATA_KEYS.has(key)) {
        this.error.set(`Field name "${f.name}" is forbidden.`);
        return;
      }
      if (seen.has(key)) {
        this.error.set(`Duplicate field name "${f.name}".`);
        return;
      }
      seen.add(key);
    }

    this.savingDocType.set(true);
    this.adminApi
      .upsertDocumentType(name, {
        description: this.docTypeDescription.trim() || null,
        classifierRules: rules,
        fields,
      })
      .subscribe({
        next: (saved) => {
          this.documentTypes.update((list) => this.upsertItem(list, saved, (x) => x.name === saved.name));
          this.statusMessage.set(`Saved document type "${saved.name}".`);
          this.savingDocType.set(false);
        },
        error: (err) => {
          this.error.set(extractAdminApiError(err, 'Failed to save document type.'));
          this.savingDocType.set(false);
        },
      });
  }

  protected editTemplate(tpl: AdminTemplateDto): void {
    this.templateId = tpl.id;
    this.templateDocType = tpl.documentType;
    this.templateSignaturesText = tpl.signatureRules.join(', ');
    const firstZone = tpl.zones[0];
    if (firstZone) {
      this.zoneFieldName = firstZone.fieldName;
      this.zoneLeft = firstZone.normalizedLeft;
      this.zoneBottom = firstZone.normalizedBottom;
      this.zoneRight = firstZone.normalizedRight;
      this.zoneTop = firstZone.normalizedTop;
    }
  }

  protected saveTemplate(): void {
    this.error.set(null);
    this.statusMessage.set(null);

    const id = this.templateId.trim();
    const documentType = this.templateDocType.trim();
    const signatureRules = this.splitList(this.templateSignaturesText);
    if (!id || !documentType) {
      this.error.set('Template ID and document type are required.');
      return;
    }
    if (signatureRules.length === 0) {
      this.error.set('At least one signature rule is required.');
      return;
    }

    const zones: TemplateZoneDto[] = [];
    if (this.zoneFieldName.trim()) {
      const coords = [this.zoneLeft, this.zoneBottom, this.zoneRight, this.zoneTop];
      if (coords.some((c) => Number.isNaN(c) || c < 0 || c > 1)) {
        this.error.set('Zone coordinates must be between 0.0 and 1.0.');
        return;
      }
      if (this.zoneLeft >= this.zoneRight || this.zoneBottom >= this.zoneTop) {
        this.error.set('Zone must satisfy left < right and bottom < top.');
        return;
      }
      zones.push({
        fieldName: this.zoneFieldName.trim(),
        normalizedLeft: this.zoneLeft,
        normalizedBottom: this.zoneBottom,
        normalizedRight: this.zoneRight,
        normalizedTop: this.zoneTop,
      });
    }

    this.savingTemplate.set(true);
    this.adminApi
      .upsertTemplate(id, {
        documentType,
        signatureRules,
        zones,
      })
      .subscribe({
        next: (saved) => {
          this.templates.update((list) => this.upsertItem(list, saved, (x) => x.id === saved.id));
          this.statusMessage.set(`Saved template "${saved.id}".`);
          this.savingTemplate.set(false);
        },
        error: (err) => {
          this.error.set(extractAdminApiError(err, 'Failed to save template.'));
          this.savingTemplate.set(false);
        },
      });
  }

  private splitList(raw: string): string[] {
    return raw
      .split(',')
      .map((s) => s.trim())
      .filter((s) => s.length > 0);
  }

  private upsertItem<T>(list: T[], item: T, match: (entry: T) => boolean): T[] {
    const idx = list.findIndex(match);
    return idx >= 0 ? list.map((x, i) => (i === idx ? item : x)) : [...list, item];
  }
}
