import { Component, DestroyRef, OnInit, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { ContractsApiService } from '../../core/contracts/contracts-api.service';
import {
  ApiAuthRequirementDto,
  ApiContractDetailDto,
  ApiContractSummaryDto,
  ApiOperationDto,
  ApiOperationKind,
  ApiSecuritySchemeDto,
  ContractKind,
} from '../../core/contracts/contracts.models';
import { I18nService } from '../../core/i18n/i18n.service';

export type AuthDisplayKind = 'unknown' | 'anonymous' | 'requirements';

interface OperationGroup {
  kind: ApiOperationKind;
  labelKey: string;
  operations: ApiOperationDto[];
}

const OPERATION_GROUPS: { kind: ApiOperationKind; labelKey: string }[] = [
  { kind: 'HttpEndpoint', labelKey: 'contracts.operations.httpEndpoints' },
  { kind: 'AsyncChannel', labelKey: 'contracts.operations.asyncChannels' },
  { kind: 'RpcMethod', labelKey: 'contracts.operations.rpcMethods' },
  { kind: 'MessageSchema', labelKey: 'contracts.operations.messageSchemas' },
];

const PAGE_SIZE = 20;

@Component({
  selector: 'app-api-contracts',
  imports: [RouterLink],
  templateUrl: './api-contracts.component.html',
  styleUrl: './api-contracts.component.css',
})
export class ApiContractsComponent implements OnInit {
  private readonly contractsApi = inject(ContractsApiService);
  private readonly route = inject(ActivatedRoute);
  private readonly destroyRef = inject(DestroyRef);
  protected readonly i18n = inject(I18nService);

  protected readonly kinds: ContractKind[] = ['OpenApi', 'AsyncApi', 'Protobuf'];

  protected readonly selectedKind = signal<ContractKind | ''>('');
  protected readonly pathFilter = signal('');
  protected readonly page = signal(1);

  protected readonly contracts = signal<ApiContractSummaryDto[]>([]);
  protected readonly totalCount = signal(0);
  protected readonly listLoading = signal(false);
  protected readonly listError = signal<string | null>(null);
  protected readonly totalPages = computed(() => Math.max(1, Math.ceil(this.totalCount() / PAGE_SIZE)));

  protected readonly selectedId = signal<string | null>(null);
  protected readonly detail = signal<ApiContractDetailDto | null>(null);
  protected readonly detailLoading = signal(false);
  protected readonly detailError = signal<string | null>(null);

  protected readonly operationGroups = computed<OperationGroup[]>(() => {
    const operations = this.detail()?.operations ?? [];
    return OPERATION_GROUPS.map((g) => ({
      ...g,
      operations: operations.filter((op) => op.operationKind === g.kind),
    })).filter((g) => g.operations.length > 0);
  });

  ngOnInit(): void {
    this.loadContracts();

    this.route.paramMap.pipe(takeUntilDestroyed(this.destroyRef)).subscribe((params) => {
      const id = params.get('id');
      this.selectedId.set(id);
      if (id) {
        this.loadDetail(id);
      } else {
        this.detail.set(null);
        this.detailError.set(null);
      }
    });
  }

  protected onKindChange(event: Event): void {
    this.selectedKind.set((event.target as HTMLSelectElement).value as ContractKind | '');
    this.page.set(1);
    this.loadContracts();
  }

  protected onPathInput(event: Event): void {
    this.pathFilter.set((event.target as HTMLInputElement).value);
  }

  protected applyFilters(event?: Event): void {
    event?.preventDefault();
    this.page.set(1);
    this.loadContracts();
  }

  protected goToPage(page: number): void {
    if (page < 1 || page > this.totalPages() || page === this.page()) {
      return;
    }
    this.page.set(page);
    this.loadContracts();
  }

  /** Anything other than an explicit `anonymous` or a non-empty requirement set is shown as unknown. */
  protected authKind(op: ApiOperationDto): AuthDisplayKind {
    const auth = op.effectiveAuth;
    if (auth?.kind === 'anonymous') {
      return 'anonymous';
    }
    if (auth?.kind === 'requirements' && this.alternatives(op).length > 0) {
      return 'requirements';
    }
    return 'unknown';
  }

  protected alternatives(op: ApiOperationDto): ApiAuthRequirementDto[][] {
    const auth = op.effectiveAuth;
    if (auth?.kind !== 'requirements' || !Array.isArray(auth.alternatives)) {
      return [];
    }
    return auth.alternatives.filter((group) => Array.isArray(group) && group.length > 0);
  }

  protected schemaJson(schema: unknown): string {
    return JSON.stringify(schema, null, 2);
  }

  protected hasSchema(schema: unknown): boolean {
    return schema !== null && schema !== undefined;
  }

  protected schemeDetails(scheme: ApiSecuritySchemeDto): string {
    const parts: string[] = [];
    if (scheme.in) {
      parts.push(`in: ${scheme.in}`);
    }
    if (scheme.parameterName) {
      parts.push(`name: ${scheme.parameterName}`);
    }
    if (scheme.scheme) {
      parts.push(`scheme: ${scheme.scheme}`);
    }
    if (scheme.bearerFormat) {
      parts.push(`bearerFormat: ${scheme.bearerFormat}`);
    }
    if (scheme.openIdConnectUrl) {
      parts.push(`openIdConnectUrl: ${scheme.openIdConnectUrl}`);
    }
    if (scheme.scopes?.length) {
      parts.push(`scopes: ${scheme.scopes.join(', ')}`);
    }
    return parts.join(' · ');
  }

  protected shortSha(sha: string | null | undefined): string {
    return sha ? sha.slice(0, 7) : '—';
  }

  private loadContracts(): void {
    this.listLoading.set(true);
    this.listError.set(null);
    this.contractsApi
      .listContracts({
        page: this.page(),
        pageSize: PAGE_SIZE,
        kind: this.selectedKind() || undefined,
        path: this.pathFilter().trim() || undefined,
      })
      .subscribe({
        next: (result) => {
          this.contracts.set(result.items);
          this.totalCount.set(result.totalCount);
          this.listLoading.set(false);
        },
        error: () => {
          this.listError.set(this.i18n.t('contracts.list.error'));
          this.listLoading.set(false);
        },
      });
  }

  private loadDetail(id: string): void {
    this.detailLoading.set(true);
    this.detailError.set(null);
    this.contractsApi.getContract(id).subscribe({
      next: (contract) => {
        this.detail.set(contract);
        this.detailLoading.set(false);
      },
      error: () => {
        this.detail.set(null);
        this.detailError.set(this.i18n.t('contracts.detail.notAvailable'));
        this.detailLoading.set(false);
      },
    });
  }
}
