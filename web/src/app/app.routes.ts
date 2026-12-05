import { Routes } from '@angular/router';
import { roleGuard } from './core/auth/role.guard';
import { ChatComponent } from './features/chat/chat.component';

export const routes: Routes = [
  { path: '', component: ChatComponent },
  {
    path: 'library',
    canActivate: [roleGuard(['Reader', 'Engineer', 'DocumentController', 'Approver', 'Admin'])],
    loadComponent: () =>
      import('./features/library/document-library.component').then((m) => m.DocumentLibraryComponent),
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