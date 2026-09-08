import { Routes } from '@angular/router';

export const routes: Routes = [
  {
    path: '',
    loadComponent: () => import('./layout/app-shell/app-shell').then((module) => module.AppShell),
    children: [
      {
        path: '',
        pathMatch: 'full',
        redirectTo: 'dashboard',
      },
      {
        path: 'dashboard',
        title: 'Dashboard | TeamTrace',
        loadComponent: () =>
          import('./features/dashboard/pages/dashboard-page/dashboard-page').then(
            (module) => module.DashboardPage,
          ),
      },
      {
        path: 'meetings',
        title: 'Meetings | TeamTrace',
        loadComponent: () =>
          import('./features/meetings/pages/meeting-list-page/meeting-list-page').then(
            (module) => module.MeetingListPage,
          ),
      },
      {
        path: 'review',
        title: 'Review queue | TeamTrace',
        loadComponent: () =>
          import('./features/review/pages/review-queue-page/review-queue-page').then(
            (module) => module.ReviewQueuePage,
          ),
      },
    ],
  },
  {
    path: '**',
    redirectTo: 'dashboard',
  },
];
