export type ContractKind = 'OpenApi' | 'AsyncApi' | 'Protobuf';

export type ApiOperationKind = 'HttpEndpoint' | 'AsyncChannel' | 'RpcMethod' | 'MessageSchema';

export interface ApiContractSummaryDto {
  id: string;
  repositoryId: string | null;
  sourceName: string;
  relativePath: string;
  contractKind: ContractKind;
  specVersion: string;
  title: string | null;
  version: string | null;
  commitSha: string | null;
  operationCount: number;
  updatedAtUtc: string;
}

export interface ApiContractPageDto {
  items: ApiContractSummaryDto[];
  totalCount: number;
  page: number;
  pageSize: number;
}

export interface ListApiContractsParams {
  page?: number;
  pageSize?: number;
  kind?: ContractKind | '';
  repositoryId?: string;
  path?: string;
}

export interface ApiSecuritySchemeDto {
  name: string;
  type: string;
  rawType: string | null;
  in: string | null;
  parameterName: string | null;
  scheme: string | null;
  bearerFormat: string | null;
  openIdConnectUrl: string | null;
  scopes: string[] | null;
}

export interface ApiAuthRequirementDto {
  scheme: string;
  scopes: string[];
}

/**
 * `unknown` means the spec declared no security metadata; it must never be presented as anonymous.
 * `anonymous` is only produced by an explicit empty security requirement (e.g. `security: []`).
 */
export type EffectiveAuthDto =
  | { kind: 'unknown' }
  | { kind: 'anonymous' }
  | { kind: 'requirements'; alternatives: ApiAuthRequirementDto[][] };

export interface ApiOperationDto {
  id: string;
  identifier: string;
  operationKind: ApiOperationKind;
  methodOrDirection: string | null;
  pathOrTopic: string | null;
  summary: string | null;
  requestSchema: unknown | null;
  responseSchema: unknown | null;
  effectiveAuth: EffectiveAuthDto | null;
}

export interface ApiContractDetailDto {
  id: string;
  repositoryId: string | null;
  sourceName: string;
  relativePath: string;
  contractKind: ContractKind;
  specVersion: string;
  title: string | null;
  version: string | null;
  commitSha: string | null;
  fileHash: string;
  dependencyFingerprint: string;
  updatedAtUtc: string;
  securitySchemes: ApiSecuritySchemeDto[];
  operations: ApiOperationDto[];
}
