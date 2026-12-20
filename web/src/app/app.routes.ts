import { Routes, UrlMatchResult, UrlSegment } from '@angular/router';
import { roleGuard } from './core/auth/role.guard';
import { ChatComponent } from './features/chat/chat.component';

export function codeSnapshotMatcher(segments: UrlSegment[]): UrlMatchResult | null {
  if (segments.length >= 4 && segments[0].path === 'code') {
    const path = segments
      .slice(3)
      .map((s) => s.path)
      .join('/');
    return {
      consumed: segments,
      posParams: {
        repo: segments[1],
        commit: segments[2],
        path: new UrlSegment(path, {}),
      },
    };
  }
  return null;
}

export const routes: Routes = [
  { path: '', component: ChatComponent },
  {
    path: 'library',
    canActivate: [roleGuard(['Reader', 'Engineer', 'DocumentController', 'Approver', 'Admin'])],
    loadComponent: () =>
      import('./features/library/document-library.component').then((m) => m.DocumentLibraryComponent),
  },
  {
    path: 'code',
    canActivate: [roleGuard(['Reader', 'Engineer', 'DocumentController', 'Approver', 'Admin'])],
    loadComponent: () =>
      import('./features/code/code-explorer.component').then((m) => m.CodeExplorerComponent),
  },
  {
    matcher: codeSnapshotMatcher,
    canActivate: [roleGuard(['Reader', 'Engineer', 'DocumentController', 'Approver', 'Admin'])],
    loadComponent: () =>
      import('./features/code/code-explorer.component').then((m) => m.CodeExplorerComponent),
  },
  {
    path: 'contracts',
    canActivate: [roleGuard(['Reader', 'Engineer', 'DocumentController', 'Approver', 'Admin'])],
    loadComponent: () =>
      import('./features/contracts/api-contracts.component').then((m) => m.ApiContractsComponent),
  },
  {
    path: 'contracts/:id',
    canActivate: [roleGuard(['Reader', 'Engineer', 'DocumentController', 'Approver', 'Admin'])],
    loadComponent: () =>
      import('./features/contracts/api-contracts.component').then((m) => m.ApiContractsComponent),
  },
  {
    path: 'impact',
    canActivate: [roleGuard(['Reader', 'Engineer', 'DocumentController', 'Approver', 'Admin'])],
    loadComponent: () =>
      import('./features/graph/impact-explorer.component').then((m) => m.ImpactExplorerComponent),
  },
  {
    path: 'impact/:nodeId',
    canActivate: [roleGuard(['Reader', 'Engineer', 'DocumentController', 'Approver', 'Admin'])],
    loadComponent: () =>
      import('./features/graph/impact-explorer.component').then((m) => m.ImpactExplorerComponent),
  },
  {
    path: 'privacy',
    canActivate: [roleGuard(['Reader', 'Engineer', 'DocumentController', 'Approver', 'Admin'])],
    loadComponent: () =>
      import('./features/privacy/data-subject-requests.component').then(
        (m) => m.DataSubjectRequestsComponent,
      ),
  },
  {
    path: 'review',
    canActivate: [roleGuard(['DocumentController', 'Admin'])],
    loadComponent: () =>
      import('./features/review/review-queue.component').then((m) => m.ReviewQueueComponent),
  },
  {
    path: 'jobs',
    canActivate: [roleGuard(['Admin'])],
    loadComponent: () =>
      import('./features/jobs/ingestion-jobs.component').then((m) => m.IngestionJobsComponent),
  },
  {
    path: 'approvals',
    canActivate: [roleGuard(['Approver', 'Admin'])],
    loadComponent: () =>
      import('./features/approvals/approvals-inbox/approvals-inbox.component').then((m) => m.ApprovalsInboxComponent),
  },
  {
    path: 'workflows/:id',
    canActivate: [roleGuard(['Reader', 'Engineer', 'DocumentController', 'Approver', 'Admin'])],
    loadComponent: () =>
      import('./features/approvals/workflow-status/workflow-status.component').then((m) => m.WorkflowStatusComponent),
  },
  {
    path: 'audit',
    canActivate: [roleGuard(['Admin'])],
    loadComponent: () =>
      import('./features/audit/audit-viewer.component').then((m) => m.AuditViewerComponent),
  },
  {
    path: 'evaluation',
    canActivate: [roleGuard(['Admin'])],
    loadComponent: () =>
      import('./features/evaluation/eval-dashboard.component').then((m) => m.EvalDashboardComponent),
  },
  {
    path: 'admin',
    canActivate: [roleGuard(['Admin'])],
    loadComponent: () =>
      import('./features/admin/admin-dashboard.component').then((m) => m.AdminDashboardComponent),
  },
];