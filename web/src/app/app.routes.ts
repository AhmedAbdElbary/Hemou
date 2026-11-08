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
    path: 'jobs',
    loadComponent: () =>
      import('./features/jobs/ingestion-jobs.component').then((m) => m.IngestionJobsComponent),
  },
];