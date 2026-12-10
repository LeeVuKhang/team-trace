import { HttpErrorResponse } from '@angular/common/http';
import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  inject,
  resource,
  signal,
} from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { WorkspaceRecord } from '../../../core/state/workspace-session';
import { Icon } from '../../../shared/icon/icon';
import { Button } from '../../../shared/ui/button';
import { Dialog } from '../../../shared/ui/dialog/dialog';
import { EmptyState } from '../../../shared/ui/empty-state/empty-state';
import { Feedback } from '../../../shared/ui/feedback/feedback';
import { FormField } from '../../../shared/ui/form-field/form-field';
import { Loading } from '../../../shared/ui/loading/loading';
import { StatusTag } from '../../../shared/ui/status-tag/status-tag';
import { PageHeader } from '../../../shared/ui/page-header/page-header';
import { IntakeApi, intakeError } from '../intake-api';

@Component({
  selector: 'app-workspace-list',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    RouterLink,
    FormsModule,
    Button,
    Dialog,
    EmptyState,
    Feedback,
    FormField,
    Loading,
    PageHeader,
    Icon,
    StatusTag,
  ],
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
  private readonly router = inject(Router);
  private readonly lifecycle = inject(DestroyRef);
  private pendingRequest?: { name: string; requestId: string };
  protected readonly page = signal(0);
  protected readonly workspaces = resource({
    params: () => ({ page: this.page() }),
    loader: ({ params }) => this.api.read<WorkspaceRecord[]>('?page=' + params.page),
  });
  protected readonly errorText = intakeError;
  protected readonly creating = signal(false);
  protected readonly saving = signal(false);
  protected readonly name = signal('');
  protected readonly createError = signal('');

  protected openCreate(): void {
    this.name.set('');
    this.createError.set('');
    this.creating.set(true);
  }

  protected async create(): Promise<void> {
    const name = this.name().trim();
    if (!name || name.length > 200 || this.saving()) return;
    if (this.pendingRequest?.name !== name)
      this.pendingRequest = { name, requestId: crypto.randomUUID() };

    this.saving.set(true);
    this.createError.set('');
    let workspaceId: string;
    try {
      ({ id: workspaceId } = await this.api.write<{ id: string }>('', this.pendingRequest));
    } catch (error) {
      if (error instanceof HttpErrorResponse && error.status === 422) {
        this.createError.set('Enter a workspace name of up to 200 characters.');
      } else if (
        error instanceof HttpErrorResponse &&
        error.error?.code === 'WorkspaceCreationLimitReached'
      ) {
        this.createError.set(
          'You’ve reached the limit of 2 workspaces you can create. You can still join existing workspaces.',
        );
      } else if (error instanceof HttpErrorResponse && error.status === 409) {
        this.pendingRequest = undefined;
        this.createError.set(
          'This creation request could not be reused. Try creating the workspace again.',
        );
      } else {
        this.createError.set(this.errorText(error));
      }
      return;
    } finally {
      this.saving.set(false);
    }

    this.pendingRequest = undefined;
    if (this.lifecycle.destroyed) return;
    this.creating.set(false);
    const navigated = await this.router
      .navigate(['/app/workspaces', workspaceId, 'home'])
      .catch(() => false);
    if (!navigated) {
      if (this.page() === 0) this.workspaces.reload();
      else this.page.set(0);
    }
  }
}
