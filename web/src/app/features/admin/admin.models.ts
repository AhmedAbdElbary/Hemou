export type DataClassification = 'Public' | 'Internal' | 'Confidential' | 'Restricted';

export interface AdminSourceDto {
  name: string;
  kind: string;
  rootPath: string;
  indexProfile: string;
  allowedPrincipals: string[];
  enabled: boolean;
  updatedAtUtc: string;
  allowExternalAiEgress?: boolean;
  dataClassification?: DataClassification;
  piiRedactionBeforeExternal?: boolean;
}

export interface UpsertAdminSourceRequest {
  kind: string;
  rootPath: string;
  indexProfile: string;
  allowedPrincipals: string[];
  enabled: boolean;
  allowExternalAiEgress?: boolean;
  dataClassification?: DataClassification;
  piiRedactionBeforeExternal?: boolean;
}

export interface AdminSourceExternalEgressRequest {
  allowExternalAiEgress: boolean;
  dataClassification: DataClassification;
  piiRedactionBeforeExternal: boolean;
}

export interface AdminJobDto {
  id: string;
  source: string;
  kind: string;
  status: string;
  retryCount: number;
  discovered: number;
  processed: number;
  failed: number;
  errorMessage?: string | null;
  requestedAtUtc: string;
  completedAtUtc?: string | null;
}

export interface AdminJobsResponse {
  items: AdminJobDto[];
  totalCount: number;
}

export interface AdminJobsQuery {
  status?: string;
  source?: string;
  limit?: number;
  offset?: number;
}

export interface AdminFormatDto {
  name: string;
  extensions: string[];
  mimeTypes: string[];
  enabled: boolean;
  maxBytes?: number | null;
  parserName?: string | null;
}

export interface UpsertAdminFormatRequest {
  extensions: string[];
  mimeTypes: string[];
  enabled: boolean;
  maxBytes?: number | null;
  parserName?: string | null;
}

export interface ClassifierRuleDto {
  pattern: string;
  weight: number;
}

export interface DocumentFieldSchemaDto {
  name: string;
  dataType: string;
  required: boolean;
  validationRegex?: string | null;
  isPersonalData: boolean;
  normalizerKey?: string | null;
  validatorKey?: string | null;
}

export interface AdminDocumentTypeDto {
  name: string;
  description?: string | null;
  classifierRules: ClassifierRuleDto[];
  fields: DocumentFieldSchemaDto[];
}

export interface UpsertAdminDocumentTypeRequest {
  description?: string | null;
  classifierRules: ClassifierRuleDto[];
  fields: DocumentFieldSchemaDto[];
}

export interface TemplateZoneDto {
  fieldName: string;
  normalizedLeft: number;
  normalizedBottom: number;
  normalizedRight: number;
  normalizedTop: number;
}

export interface AdminTemplateDto {
  id: string;
  documentType: string;
  signatureRules: string[];
  zones: TemplateZoneDto[];
}

export interface UpsertAdminTemplateRequest {
  documentType: string;
  signatureRules: string[];
  zones: TemplateZoneDto[];
}

export interface AdminIndexProfileDto {
  name: string;
  embeddingModel: string;
  embeddingDimensions: number;
  fullTextConfig: string;
  targetTokens: number;
  maxTokens: number;
  overlapTokens: number;
  embeddingProviderId?: string | null;
  extractionProviderId?: string | null;
  ocrProviderId?: string | null;
}

export interface UpsertAdminIndexProfileRequest {
  embeddingModel: string;
  embeddingDimensions: number;
  fullTextConfig: string;
  targetTokens: number;
  maxTokens: number;
  overlapTokens: number;
  embeddingProviderId?: string | null;
  extractionProviderId?: string | null;
  ocrProviderId?: string | null;
}

export interface AdminIndexProfileProvidersRequest {
  embeddingProviderId?: string | null;
  extractionProviderId?: string | null;
  ocrProviderId?: string | null;
}

export type AiProviderKind =
  | 'Ollama'
  | 'AzureOpenAI'
  | 'OpenAI'
  | 'CopilotSdk'
  | 'OpenAICompatible'
  | 'ExternalOcrHttp';

export type AiAuthScheme = 'none' | 'bearer' | 'api-key' | 'custom-header';

export interface AdminAiProviderDto {
  id: string;
  role: string;
  provider: AiProviderKind;
  endpoint?: string | null;
  model: string;
  deploymentName?: string | null;
  secretRef?: string | null;
  hasSecret: boolean;
  isActive: boolean;
  supportsEmbeddings?: boolean;
  supportsExtraction?: boolean;
  supportsOcr?: boolean;
  authScheme?: AiAuthScheme;
  authHeaderName?: string | null;
  isExternal?: boolean;
  embeddingDimensions?: number | null;
  maxRequestsPerMinute?: number | null;
  maxTokensPerDay?: number | null;
}

export interface UpsertAdminAiProviderRequest {
  role: string;
  provider: AiProviderKind;
  endpoint?: string | null;
  model: string;
  deploymentName?: string | null;
  secretRef?: string | null;
  isActive: boolean;
  supportsEmbeddings?: boolean;
  supportsExtraction?: boolean;
  supportsOcr?: boolean;
  authScheme?: AiAuthScheme;
  authHeaderName?: string | null;
  isExternal?: boolean;
  embeddingDimensions?: number | null;
  maxRequestsPerMinute?: number | null;
  maxTokensPerDay?: number | null;
}

export interface AdminAiProviderTestConnectionResult {
  status: 'ok' | 'failed';
  latencyMs: number;
  model: string;
  dimensions?: number | null;
  errorCode?: string | null;
}

export interface AdminSettingsDto {
  ocrEnabled: boolean;
  ocrLanguages: string[];
  maxUploadBytes: number;
  workerTimeoutSeconds: number;
  workerMemoryMb: number;
  retrievalCacheEnabled: boolean;
  retrievalCacheTtlSeconds: number;
}

export interface AdminReprocessRequest {
  source: string | null;
  onlyOutdated: boolean;
}

export interface AdminReprocessResponse {
  queuedJobIds: string[];
}

export const FORBIDDEN_METADATA_KEYS = new Set([
  'allowed_principals',
  'allowedprincipals',
  'acl',
  'principals',
]);

export function extractAdminApiError(err: unknown, fallback = 'Request failed.'): string {
  if (!err || typeof err !== 'object') {
    return fallback;
  }
  const httpErr = err as {
    status?: number;
    message?: string;
    error?: {
      title?: string;
      detail?: string;
      errors?: Record<string, string[]>;
    } | string;
  };
  if (typeof httpErr.error === 'string' && httpErr.error.trim().length > 0) {
    return httpErr.error;
  }
  if (httpErr.error && typeof httpErr.error === 'object') {
    const problem = httpErr.error;
    if (problem.errors && typeof problem.errors === 'object') {
      const messages = Object.entries(problem.errors)
        .flatMap(([field, msgs]) => (Array.isArray(msgs) ? msgs.map((m) => (field ? `${field}: ${m}` : m)) : []));
      if (messages.length > 0) {
        return messages.join(' ');
      }
    }
    if (problem.detail) {
      return problem.detail;
    }
    if (problem.title) {
      return problem.title;
    }
  }
  if (httpErr.message) {
    return httpErr.message;
  }
  return fallback;
}
