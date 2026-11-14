import { Routes } from '@angular/router';
import { ChatComponent } from './features/chat/chat.component';

export const routes: Routes = [
  { path: '', component: ChatComponent },
  {
    path: 'library',
    loadComponent: () =>
      import('./features/library/document-library.component').then((m) => m.DocumentLibraryComponent),
  },
  {
    path: 'review',
    loadComponent: () =>
      import('./features/review/review-queue.component').then((m) => m.ReviewQueueComponent),
  },
  {
    path: 'jobs',
    loadComponent: () =>
      import('./features/jobs/ingestion-jobs.component').then((m) => m.IngestionJobsComponent),
  },
];