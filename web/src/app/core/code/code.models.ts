export interface CodeRepositoryDto {
  id: string;
  name: string;
  remoteUrl: string;
  branch: string;
  lastSyncedCommitSha: string | null;
  updatedAtUtc: string;
}

export interface CodeSyncResultDto {
  repositoryName: string;
  commitSha: string;
  mode: 'Initial' | 'Incremental' | 'AclOnly' | 'Unchanged';
  filesProcessed: number;
  filesRemoved: number;
}

export interface CodeSymbolDto {
  id: string;
  codeUnitId: string;
  repositoryName: string;
  relativePath: string;
  kind: string;
  fullyQualifiedName: string;
  signature: string;
  docComment: string | null;
  startLine: number;
  endLine: number;
  commitSha: string;
  citation: string;
}

export interface SearchCodeSymbolsParams {
  q?: string;
  repo?: string;
  language?: string;
  kind?: string;
  limit?: number;
}

export interface CodeSnapshotDto {
  repositoryName: string;
  relativePath: string;
  commitSha: string;
  language: string;
  lineCount: number;
  content: string;
  lines: string[];
}
