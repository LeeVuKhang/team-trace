import { ReviewApi } from '../persisted-review/review-api';
import { Page } from '../persisted-review/review-models';

export const jiraProvider = 'jira-cloud';

interface JiraProject {
  baseUrl: string;
  projectId: string;
  issueTypeId: string;
}

export interface JiraConnection extends JiraProject {
  id: string;
  enabled: boolean;
  version: number;
}

export interface JiraTarget extends JiraProject {
  reference: string;
}

export function jiraSite(project: JiraProject): string {
  return URL.parse(project.baseUrl)?.hostname ?? project.baseUrl;
}

export function readJiraConnections(api: ReviewApi, workspace: string) {
  return api.get<Page<JiraConnection>>(workspace + '/integration-connections', {
    provider: jiraProvider,
    enabledOnly: true,
  });
}
