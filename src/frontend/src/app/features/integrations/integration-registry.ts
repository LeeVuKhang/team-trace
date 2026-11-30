import { Observable, map } from 'rxjs';
import { Route } from '@angular/router';
import { IconName } from '../../shared/icon/icon';
import { ReviewApi } from '../persisted-review/review-api';
import { jiraProvider, jiraSite, readJiraConnections } from './jira-integration';

export interface IntegrationSummary {
  status: 'Enabled' | 'Not set up' | 'Needs attention' | 'Unavailable';
  detail?: string;
}

export interface IntegrationDefinition {
  id: string;
  name: string;
  description: string;
  icon: IconName;
  loadComponent: NonNullable<Route['loadComponent']>;
  summary: (api: ReviewApi, workspace: string) => Observable<IntegrationSummary>;
}

export const integrationRegistry: readonly IntegrationDefinition[] = [
  {
    id: jiraProvider,
    name: 'Jira Cloud',
    description: 'Send confirmed tasks to a Jira project.',
    icon: 'link',
    loadComponent: () => import('./jira-settings/jira-settings').then((m) => m.JiraSettings),
    summary: (api, workspace) =>
      readJiraConnections(api, workspace).pipe(
        map(({ items }): IntegrationSummary => {
          if (items.length > 1)
            return { status: 'Needs attention', detail: 'Select one project in Jira settings.' };
          const project = items[0];
          return project
            ? {
                status: 'Enabled',
                detail: 'Project ' + project.projectId + ' · ' + jiraSite(project),
              }
            : { status: 'Not set up' };
        }),
      ),
  },
];
