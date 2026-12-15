import { integrationRegistry } from './features/integrations/integration-registry';
import { WorkspaceSession } from './core/state/workspace-session';
import { workspaceGuard, unsavedChangesGuard } from './core/guards/workspace-guards';
import { inject } from '@angular/core';
import { Router, Routes } from '@angular/router';
import { accountPanelEntry } from './core/auth/account-panel-entry';
import { authGuard } from './core/auth/auth-guard';
import { LandingPage } from './features/landing/pages/landing-page/landing-page';

const authPage = () =>
  import('./features/auth/pages/auth-page/auth-page').then((module) => module.AuthPage);

const workspaceRoutes: Routes = [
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
      import('./features/system/pages/system-page/system-page').then((module) => module.SystemPage),
    data: { mode: 'access-denied' },
  },
  {
    path: 'settings',
    loadComponent: () =>
      import('./layout/settings-shell/settings-shell').then((m) => m.SettingsShell),
    children: [
      { path: '', pathMatch: 'full', redirectTo: 'general' },
      {
        path: 'general',
        title: 'Workspace details | TeamTrace',
        loadComponent: () =>
          import('./features/settings/pages/general-settings-page/general-settings-page').then(
            (m) => m.GeneralSettingsPage,
          ),
        canDeactivate: [unsavedChangesGuard],
      },
      {
        path: 'members',
        title: 'People | TeamTrace',
        loadComponent: () =>
          import('./features/settings/pages/members-page/members-page').then((m) => m.MembersPage),
      },
      {
        path: 'integrations',
        title: 'Integrations | TeamTrace',
        loadComponent: () =>
          import('./features/settings/pages/integrations-page/integrations-page').then(
            (m) => m.IntegrationsPage,
          ),
        canDeactivate: [unsavedChangesGuard],
      },
    ],
  },
  {
    path: 'notifications',
    title: 'Notifications | TeamTrace',
    loadComponent: () =>
      import('./features/notifications/pages/notifications-page/notifications-page').then(
        (m) => m.NotificationsPage,
      ),
  },
  {
    path: 'search',
    title: 'Search workspace | TeamTrace',
    loadComponent: () =>
      import('./features/search/pages/search-page/search-page').then((m) => m.SearchPage),
  },
  { path: '', pathMatch: 'full', redirectTo: 'home' },
];

export const routes: Routes = [
  {
    path: 'app/workspaces/:workspaceId/settings/integrations',
    pathMatch: 'full',
    redirectTo: '/app/workspaces/:workspaceId/integrations',
  },
  {
    path: 'app/workspaces/:workspaceId',
    canActivate: [authGuard],
    providers: [WorkspaceSession],
    data: { production: true },
    loadComponent: () => import('./layout/app-shell/app-shell').then((m) => m.AppShell),
    children: [
      { path: '', pathMatch: 'full', redirectTo: 'home' },
      ...['home', 'review'].map((path) => ({
        path,
        title: path === 'home' ? 'Home | TeamTrace' : 'Review inbox | TeamTrace',
        data: { inbox: path === 'review' },
        loadComponent: () =>
          import('./features/intake/workspace-overview/workspace-overview').then(
            (m) => m.WorkspaceOverview,
          ),
      })),
      {
        path: 'meetings',
        pathMatch: 'full',
        title: 'Meetings | TeamTrace',
        loadComponent: () => import('./features/intake/intake-page').then((m) => m.IntakePage),
      },
      {
        path: 'meetings/:meetingId/transcript',
        title: 'Transcript | TeamTrace',
        loadComponent: () =>
          import('./features/intake/meeting-source/meeting-source').then((m) => m.MeetingSource),
      },
      {
        path: 'meetings/:meetingId',
        loadComponent: () =>
          import('./features/persisted-review/review-shell/review-shell').then(
            (m) => m.ReviewShell,
          ),
        children: [
          {
            path: '',
            title: 'Meeting analysis | TeamTrace',
            loadComponent: () =>
              import('./features/persisted-review/meeting-review-page/meeting-review-page').then(
                (m) => m.MeetingReviewPage,
              ),
          },
          {
            path: 'runs/:runId',
            title: 'Analysis results | TeamTrace',
            loadComponent: () =>
              import('./features/persisted-review/meeting-review-page/meeting-review-page').then(
                (m) => m.MeetingReviewPage,
              ),
          },
          {
            path: 'outcomes/:outcomeId',
            title: 'Outcome review | TeamTrace',
            loadComponent: () =>
              import('./features/persisted-review/persisted-outcome-page/persisted-outcome-page').then(
                (m) => m.PersistedOutcomePage,
              ),
          },
        ],
      },
      {
        path: 'decisions',
        title: 'Decision Ledger | TeamTrace',
        loadComponent: () =>
          import('./features/persisted-review/decision-ledger-page/decision-ledger-page').then(
            (m) => m.DecisionLedgerPage,
          ),
      },
      {
        path: 'calendar',
        title: 'Team calendar | TeamTrace',
        loadComponent: () =>
          import('./features/team-calendar/team-calendar-page/team-calendar-page').then(
            (m) => m.TeamCalendarPage,
          ),
      },
      {
        path: 'history',
        title: 'Workspace history | TeamTrace',
        loadComponent: () =>
          import('./features/intake/workspace-history/workspace-history').then(
            (m) => m.WorkspaceHistory,
          ),
      },
      {
        path: 'integrations',
        children: [
          {
            path: '',
            pathMatch: 'full',
            title: 'Integrations | TeamTrace',
            loadComponent: () =>
              import('./features/integrations/integration-catalog/integration-catalog').then(
                (m) => m.IntegrationCatalog,
              ),
          },
          ...integrationRegistry.map((entry) => ({
            path: entry.id,
            title: entry.name + ' | TeamTrace',
            loadComponent: entry.loadComponent,
          })),
        ],
      },
      {
        path: 'settings',
        loadComponent: () =>
          import('./layout/settings-shell/settings-shell').then((m) => m.SettingsShell),
        children: [
          { path: '', pathMatch: 'full', redirectTo: 'general' },
          ...['general', 'members'].map((section) => ({
            path: section,
            title: 'Workspace settings | TeamTrace',
            data: { section },
            loadComponent: () =>
              import('./features/intake/workspace-settings/workspace-settings').then(
                (m) => m.WorkspaceSettings,
              ),
          })),
        ],
      },
    ],
  },
  {
    path: 'app/workspaces',
    canActivate: [authGuard],
    data: { production: true },
    loadComponent: () => import('./layout/app-shell/app-shell').then((m) => m.AppShell),
    children: [
      {
        path: '',
        title: 'Workspaces | TeamTrace',
        loadComponent: () =>
          import('./features/intake/workspace-list/workspace-list').then((m) => m.WorkspaceList),
      },
    ],
  },
  {
    path: '',
    pathMatch: 'full',
    title: 'Meetings with clear next steps | TeamTrace',
    component: LandingPage,
  },
  { path: 'login', title: 'Sign in | TeamTrace', loadComponent: authPage },
  {
    // Not behind authGuard: the page keeps the invite token across sign-in itself.
    path: 'app/invitation',
    title: 'Workspace invitation | TeamTrace',
    loadComponent: () =>
      import('./features/people/invitation-page/invitation-page').then((m) => m.InvitationPage),
  },
  {
    path: 'session-ended',
    title: 'Session ended | TeamTrace',
    loadComponent: () =>
      import('./features/auth/pages/session-ended-page/session-ended-page').then(
        (module) => module.SessionEndedPage,
      ),
  },
  ...['signup', 'signup-ready', 'forgot-password', 'reset-ready'].map((path) => ({
    path,
    pathMatch: 'full' as const,
    redirectTo: () =>
      inject(Router).createUrlTree(['/login'], {
        queryParams: { notice: path.startsWith('signup') ? 'registration' : 'password' },
      }),
  })),
  { path: 'account/notifications', pathMatch: 'full', redirectTo: 'account/profile' },
  {
    path: 'account',
    children: [
      { path: '', pathMatch: 'full', redirectTo: 'profile' },
      ...['profile', 'security'].map((mode) => ({
        path: mode,
        data: { mode },
        canActivate: [accountPanelEntry],
        loadComponent: () => import('./layout/app-shell/app-shell').then((m) => m.AppShell),
      })),
    ],
  },
  {
    path: '',
    loadComponent: () => import('./layout/app-shell/app-shell').then((m) => m.AppShell),
    children: [
      {
        path: 'workspaces',
        title: 'Your workspaces | TeamTrace',
        loadComponent: () =>
          import('./features/workspaces/pages/workspaces-page/workspaces-page').then(
            (m) => m.WorkspacesPage,
          ),
      },
      {
        path: 'w/:workspaceId',
        canActivate: [workspaceGuard],
        runGuardsAndResolvers: 'paramsChange',
        children: workspaceRoutes,
      },
      {
        path: 'demo/account',
        loadComponent: () =>
          import('./layout/settings-shell/settings-shell').then((m) => m.SettingsShell),
        data: { scope: 'account' },
        children: [
          { path: '', pathMatch: 'full', redirectTo: 'profile' },
          ...['profile', 'notifications', 'security'].map((mode) => ({
            path: mode,
            title: mode.charAt(0).toUpperCase() + mode.slice(1) + ' | TeamTrace',
            data: { mode },
            loadComponent: () =>
              import('./features/account/pages/account-page/account-page').then(
                (m) => m.AccountPage,
              ),
            canDeactivate: [unsavedChangesGuard],
          })),
        ],
      },
      {
        path: 'help',
        title: 'Help | TeamTrace',
        loadComponent: () =>
          import('./features/help/pages/help-page/help-page').then((m) => m.HelpPage),
      },
      {
        path: 'workspace-unavailable',
        title: 'Workspace unavailable | TeamTrace',
        loadComponent: () =>
          import('./features/system/pages/system-page/system-page').then((m) => m.SystemPage),
        data: { mode: 'workspace-unavailable' },
      },
      { path: 'dashboard', pathMatch: 'full', redirectTo: 'w/product-team/home' },
      { path: 'inbox', pathMatch: 'full', redirectTo: 'w/product-team/review' },
      { path: 'import', pathMatch: 'full', redirectTo: 'w/product-team/meetings/import' },
      {
        path: 'transcript',
        pathMatch: 'full',
        redirectTo: 'w/product-team/meetings/import-preview/transcript',
      },
      { path: 'home', pathMatch: 'full', redirectTo: 'w/product-team/home' },
      { path: 'meetings/import', pathMatch: 'full', redirectTo: 'w/product-team/meetings/import' },
      {
        path: 'meetings/:meetingId/transcript',
        pathMatch: 'full',
        redirectTo: 'w/product-team/meetings/:meetingId/transcript',
      },
      { path: 'meetings', pathMatch: 'full', redirectTo: 'w/product-team/meetings' },
      {
        path: 'meetings/:meetingId',
        pathMatch: 'full',
        redirectTo: 'w/product-team/meetings/:meetingId',
      },
      {
        path: 'review/:meetingId/:outcomeId',
        pathMatch: 'full',
        redirectTo: 'w/product-team/review/:meetingId/:outcomeId',
      },
      {
        path: 'review/:meetingId',
        pathMatch: 'full',
        redirectTo: 'w/product-team/review/:meetingId',
      },
      { path: 'review', pathMatch: 'full', redirectTo: 'w/product-team/review' },
      { path: 'confirmed', pathMatch: 'full', redirectTo: 'w/product-team/confirmed' },
      {
        path: 'handoff/:meetingId',
        pathMatch: 'full',
        redirectTo: 'w/product-team/handoff/:meetingId',
      },
      { path: 'handoff', pathMatch: 'full', redirectTo: 'w/product-team/handoff' },
      {
        path: 'history/:eventId',
        pathMatch: 'full',
        redirectTo: 'w/product-team/history/:eventId',
      },
      { path: 'history', pathMatch: 'full', redirectTo: 'w/product-team/history' },
      { path: 'access-denied', pathMatch: 'full', redirectTo: 'w/product-team/access-denied' },
    ],
  },
  {
    path: '**',
    title: 'Page not found | TeamTrace',
    loadComponent: () =>
      import('./features/system/pages/system-page/system-page').then((m) => m.SystemPage),
    data: { mode: 'not-found' },
  },
];
