import { ChangeDetectionStrategy, Component, inject, resource, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { WorkspaceRecord } from '../../../core/state/workspace-session';
import { Icon } from '../../../shared/icon/icon';
import { Button } from '../../../shared/ui/button';
import { EmptyState } from '../../../shared/ui/empty-state/empty-state';
import { Feedback } from '../../../shared/ui/feedback/feedback';
import { Loading } from '../../../shared/ui/loading/loading';
import { StatusTag } from '../../../shared/ui/status-tag/status-tag';
import { PageHeader } from '../../../shared/ui/page-header/page-header';
import { IntakeApi, intakeError } from '../intake-api';

@Component({
  selector: 'app-workspace-list',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [RouterLink, Button, EmptyState, Feedback, Loading, PageHeader, Icon, StatusTag],
  templateUrl: './workspace-list.html',
  styles: `
    .workspace-row {
      border-radius: 12px;
      text-decoration: none;
    }
    .workspace-row:hover {
      background: var(--wash);
    }
    .workspace-row > app-icon {
      flex: 0 0 18px;
      color: var(--teal);
    }
    .workspace-row:hover > app-icon {
      transform: translateX(3px);
    }
    .workspace-row > app-icon {
      transition: transform var(--fast);
    }
    li + li {
      border-top: 1px solid var(--line);
    }
  `,
})
export class WorkspaceList {
  private readonly api = inject(IntakeApi);
  protected readonly page = signal(0);
  protected readonly workspaces = resource({
    params: () => ({ page: this.page() }),
    loader: ({ params }) => this.api.read<WorkspaceRecord[]>('?page=' + params.page),
  });
  protected readonly errorText = intakeError;
}
