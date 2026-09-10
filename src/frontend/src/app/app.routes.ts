import { Routes } from '@angular/router';
import { LandingPage } from './features/landing/pages/landing-page/landing-page';

const authPage = () =>
  import('./features/auth/pages/auth-page/auth-page').then((module) => module.AuthPage);

export const routes: Routes = [
  {
    path: '',
    pathMatch: 'full',
    title: 'Meetings with clear next steps | TeamTrace',
    component: LandingPage,
  },
  { path: 'login', title: 'Sign in | TeamTrace', loadComponent: authPage, data: { mode: 'login' } },
  {
    path: 'signup',
    title: 'Create account | TeamTrace',
    loadComponent: authPage,
    data: { mode: 'signup' },
  },
  {
    path: 'forgot-password',
    title: 'Reset password | TeamTrace',
    loadComponent: authPage,
    data: { mode: 'forgot-password' },
  },
  {
    path: 'signup-ready',
    title: 'Your next step | TeamTrace',
    loadComponent: authPage,
    data: { mode: 'signup-ready' },
  },
  {
    path: 'reset-ready',
    title: 'Reset preview | TeamTrace',
    loadComponent: authPage,
    data: { mode: 'reset-ready' },
  },
  {
    path: '',
    loadComponent: () => import('./layout/app-shell/app-shell').then((module) => module.AppShell),
    children: [
      { path: 'dashboard', pathMatch: 'full', redirectTo: 'home' },
      { path: 'inbox', pathMatch: 'full', redirectTo: 'review' },
      { path: 'import', pathMatch: 'full', redirectTo: 'meetings/import' },
      { path: 'transcript', pathMatch: 'full', redirectTo: 'meetings/import-preview/transcript' },
      {
        path: 'home',
        title: 'Home | TeamTrace',
        loadComponent: () =>
          import('./features/dashboard/pages/dashboard-page/dashboard-page').then(
            (module) => module.DashboardPage,
          ),
      },
      {
        path: 'meetings/import',
        title: 'Add transcript | TeamTrace',
        loadComponent: () =>
          import('./features/meetings/pages/transcript-page/transcript-page').then(
            (module) => module.TranscriptPage,
          ),
        data: { mode: 'import' },
      },
      {
        path: 'meetings/:meetingId/transcript',
        title: 'Transcript | TeamTrace',
        loadComponent: () =>
          import('./features/meetings/pages/transcript-page/transcript-page').then(
            (module) => module.TranscriptPage,
          ),
        data: { mode: 'preview' },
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
        path: 'meetings/:meetingId',
        title: 'Meeting detail | TeamTrace',
        loadComponent: () =>
          import('./features/meetings/pages/meeting-detail-page/meeting-detail-page').then(
            (module) => module.MeetingDetailPage,
          ),
      },
      {
        path: 'review/:meetingId/:outcomeId',
        title: 'Review outcome | TeamTrace',
        loadComponent: () =>
          import('./features/review/pages/outcome-review-page/outcome-review-page').then(
            (module) => module.OutcomeReviewPage,
          ),
      },
      {
        path: 'review/:meetingId',
        title: 'Review meeting | TeamTrace',
        loadComponent: () =>
          import('./features/review/pages/review-overview-page/review-overview-page').then(
            (module) => module.ReviewOverviewPage,
          ),
      },
      {
        path: 'review',
        title: 'Review inbox | TeamTrace',
        loadComponent: () =>
          import('./features/review/pages/review-queue-page/review-queue-page').then(
            (module) => module.ReviewQueuePage,
          ),
      },
      {
        path: 'confirmed',
        title: 'Confirmed tasks | TeamTrace',
        loadComponent: () =>
          import('./features/review/pages/confirmed-tasks-page/confirmed-tasks-page').then(
            (module) => module.ConfirmedTasksPage,
          ),
      },
      {
        path: 'handoff/:meetingId',
        title: 'Handoff preview | TeamTrace',
        loadComponent: () =>
          import('./features/handoff/pages/handoff-flow-page/handoff-flow-page').then(
            (module) => module.HandoffFlowPage,
          ),
      },
      {
        path: 'handoff',
        title: 'Handoff preview | TeamTrace',
        loadComponent: () =>
          import('./features/handoff/pages/handoff-flow-page/handoff-flow-page').then(
            (module) => module.HandoffFlowPage,
          ),
      },
      {
        path: 'history/:eventId',
        title: 'Audit record | TeamTrace',
        loadComponent: () =>
          import('./features/history/pages/history-page/history-page').then(
            (module) => module.HistoryPage,
          ),
      },
      {
        path: 'history',
        title: 'History | TeamTrace',
        loadComponent: () =>
          import('./features/history/pages/history-page/history-page').then(
            (module) => module.HistoryPage,
          ),
      },
      {
        path: 'access-denied',
        title: 'Access unavailable | TeamTrace',
        loadComponent: () =>
          import('./features/system/pages/system-page/system-page').then(
            (module) => module.SystemPage,
          ),
        data: { mode: 'access-denied' },
      },
    ],
  },
  {
    path: '**',
    title: 'Page not found | TeamTrace',
    loadComponent: () =>
      import('./features/system/pages/system-page/system-page').then((module) => module.SystemPage),
    data: { mode: 'not-found' },
  },
];
