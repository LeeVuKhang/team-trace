import { HttpErrorResponse } from '@angular/common/http';
import { Location } from '@angular/common';
import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  computed,
  inject,
  signal,
} from '@angular/core';
import { rxResource } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { firstValueFrom, switchMap, of } from 'rxjs';
import { WorkspaceSession } from '../../../core/state/workspace-session';
import { Button } from '../../../shared/ui/button';
import { Dialog } from '../../../shared/ui/dialog/dialog';
import { Feedback } from '../../../shared/ui/feedback/feedback';
import { FormField } from '../../../shared/ui/form-field/form-field';
import { Icon } from '../../../shared/icon/icon';
import { PageHeader } from '../../../shared/ui/page-header/page-header';
import { SettingsSection } from '../../../shared/ui/settings-section/settings-section';
import { StatusTag } from '../../../shared/ui/status-tag/status-tag';
import { ReviewApi, part, reviewError } from '../../persisted-review/review-api';
import { JiraConnection, JiraTarget, jiraSite, readJiraConnections } from '../jira-integration';

const jiraSetupErrors: Record<string, string> = {
  cancelled: 'Jira access was not granted. You can try again.',
  JiraInvalidProject: 'Enter a Jira Cloud site URL, a project key, and an issue type.',
  JiraSiteNotGranted: 'Grant access to the Jira site you entered when Atlassian asks.',
  JiraProjectUnavailable: 'Check the project key and your Jira permission to create issues.',
  JiraIssueTypeUnavailable: 'Check the name of an issue type you can create in that Jira project.',
  JiraProjectAlreadyConnected: 'This workspace already has a connected Jira project.',
  JiraReconnectRequired: 'Atlassian could not complete authorization. Start the connection again.',
  JiraOAuthUnavailable: 'Jira authorization is temporarily unavailable. Try again later.',
  PermissionDenied: 'Only the workspace owner can connect Jira.',
  WorkspaceArchived: 'An archived workspace cannot connect Jira.',
};

@Component({
  selector: 'app-jira-settings',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    Button,
    Dialog,
    Feedback,
    FormField,
    FormsModule,
    Icon,
    PageHeader,
    SettingsSection,
    StatusTag,
    RouterLink,
  ],
  templateUrl: './jira-settings.html',
  styles: `
    .back {
      margin-bottom: 12px;
      padding-inline-start: 0;
    }
    .project {
      display: flex;
      flex-wrap: wrap;
      align-items: center;
      gap: 8px 12px;
    }
    .project strong {
      overflow-wrap: anywhere;
    }
    .project-site {
      margin: 4px 0 0;
      overflow-wrap: anywhere;
    }
    .options {
      margin-top: 20px;
    }
    summary {
      display: list-item;
      width: fit-content;
      min-height: 44px;
      padding-block: 10px;
      color: var(--teal);
      cursor: pointer;
    }
    .scope-summary {
      margin: 18px 0;
    }
  `,
})
export class JiraSettings {
  private readonly api = inject(ReviewApi);
  private readonly destroy = inject(DestroyRef);
  protected readonly space = inject(WorkspaceSession);
  protected readonly canManage = computed(
    () => this.space.access()?.role === 'Owner' && this.space.access()?.canWrite,
  );
  protected readonly connections = rxResource({
    params: () => this.space.path(),
    stream: ({ params }) => readJiraConnections(this.api, params),
  });
  protected readonly connecting = signal(false);
  protected readonly disconnecting = signal<JiraConnection | null>(null);
  protected readonly selection = signal('');
  protected readonly targets = rxResource({
    params: () => (this.connecting() && this.canManage() ? this.space.path() : undefined),
    stream: ({ params }) => this.api.get<JiraTarget[]>(params + '/integration-targets'),
  });
  protected readonly oauth = rxResource({
    params: () => (this.connecting() && this.canManage() ? this.space.path() : undefined),
    stream: ({ params }) =>
      this.api.get<{ enabled: boolean }>(params + '/integration-connections/jira/oauth'),
  });
  protected readonly selected = computed(() => {
    const targets = this.targets.hasValue() ? this.targets.value() : [];
    return targets.length === 1
      ? targets[0]
      : targets.find((target) => target.reference === this.selection());
  });
  protected readonly busy = signal(false);
  protected readonly error = signal('');
  protected readonly status = signal('');
  protected readonly site = jiraSite;
  protected readonly errorText = reviewError;
  protected jiraSiteUrl = '';
  protected jiraProjectKey = '';
  protected jiraIssueType = 'Task';

  constructor() {
    const result = inject(ActivatedRoute).snapshot.queryParamMap.get('jira');
    const location = inject(Location);
    if (result) {
      if (result === 'connected') this.status.set('Jira project connected.');
      else this.error.set(jiraSetupErrors[result] ?? 'Jira could not be connected.');
      const path = location.path().split('?')[0];
      location.replaceState(path);
    }
  }

  protected start(): void {
    this.error.set('');
    this.status.set('');
    this.selection.set('');
    this.connecting.set(true);
  }

  protected askDisconnect(project: JiraConnection): void {
    this.error.set('');
    this.status.set('');
    this.disconnecting.set(project);
  }

  protected async connect(): Promise<void> {
    const project = this.selected();
    if (!project || !this.connections.hasValue() || this.connections.value().items.length) return;
    const endpoint = this.space.path() + '/integration-connections';
    await this.save(
      () =>
        firstValueFrom(
          this.api.post<JiraConnection>(endpoint, { targetReference: project.reference }).pipe(
            switchMap((connection) =>
              connection.enabled
                ? of(connection)
                : this.api.patch<JiraConnection>(endpoint + '/' + part(connection.id), {
                    enabled: true,
                    expectedVersion: connection.version,
                  }),
            ),
          ),
        ),
      'Jira project enabled.',
    );
  }

  protected async authorizeJira(): Promise<void> {
    if (!this.canManage() || this.busy() || !this.jiraSetupReady()) return;
    const workspace = this.space.path();
    this.busy.set(true);
    this.error.set('');
    try {
      const result = await firstValueFrom(
        this.api.post<{ authorizationUrl: string }>(
          workspace + '/integration-connections/jira/oauth',
          {
            site: this.jiraSiteUrl,
            projectKey: this.jiraProjectKey,
            issueType: this.jiraIssueType,
          },
        ),
      );
      if (this.destroy.destroyed || this.space.path() !== workspace) return;
      const url = new URL(result.authorizationUrl);
      if (url.origin !== 'https://auth.atlassian.com' || url.pathname !== '/authorize') {
        this.error.set(jiraSetupErrors['JiraOAuthUnavailable']);
        return;
      }
      window.location.assign(url.href);
    } catch (error) {
      if (this.destroy.destroyed || this.space.path() !== workspace) return;
      const code = error instanceof HttpErrorResponse ? error.error?.code : undefined;
      this.error.set(jiraSetupErrors[code] ?? reviewError(error));
    } finally {
      this.busy.set(false);
    }
  }

  protected jiraSetupReady(): boolean {
    return Boolean(
      this.jiraSiteUrl.trim() && this.jiraProjectKey.trim() && this.jiraIssueType.trim(),
    );
  }

  protected async disconnect(project: JiraConnection): Promise<void> {
    const endpoint = this.space.path() + '/integration-connections/' + part(project.id);
    await this.save(
      () =>
        firstValueFrom(
          this.api.patch<JiraConnection>(endpoint, {
            enabled: false,
            expectedVersion: project.version,
          }),
        ),
      'Jira project disconnected.',
    );
  }

  private async save(write: () => Promise<JiraConnection>, message: string): Promise<void> {
    if (!this.canManage() || this.busy()) return;
    const workspace = this.space.path();
    this.busy.set(true);
    this.error.set('');
    this.status.set('');
    try {
      await write();
      if (this.destroy.destroyed || this.space.path() !== workspace) return;
      this.connecting.set(false);
      this.disconnecting.set(null);
      this.connections.reload();
      this.status.set(message);
    } catch (error) {
      if (this.destroy.destroyed || this.space.path() !== workspace) return;
      this.error.set(reviewError(error));
      if (error instanceof HttpErrorResponse && error.status === 409) {
        this.connecting.set(false);
        this.disconnecting.set(null);
        this.connections.reload();
      }
    } finally {
      this.busy.set(false);
    }
  }
}
