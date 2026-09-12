import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { Router, RouterLink } from '@angular/router';
import {
  FormField as SignalField,
  form,
  required,
  maxLength,
  submit,
} from '@angular/forms/signals';
import { WorkspaceDirectory } from '../../../../core/state/workspace-directory';
import { Button } from '../../../../shared/ui/button';
import { PageHeader } from '../../../../shared/ui/page-header/page-header';
import { EmptyState } from '../../../../shared/ui/empty-state/empty-state';
import { FormField } from '../../../../shared/ui/form-field/form-field';
import { Dialog } from '../../../../shared/ui/dialog/dialog';
import { ListToolbar } from '../../../../shared/ui/list-toolbar/list-toolbar';
import { Icon } from '../../../../shared/icon/icon';

@Component({
  selector: 'app-workspaces-page',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    RouterLink,
    SignalField,
    Button,
    PageHeader,
    EmptyState,
    FormField,
    Dialog,
    ListToolbar,
    Icon,
  ],
  template: `
    <app-page-header
      eyebrow="Your team, connected"
      title="Your workspaces"
      description="A place for each team. Keep conversations, evidence, and reviewed outcomes together."
    >
      <button
        [ttButton]="creating() ? 'secondary' : 'primary'"
        type="button"
        (click)="startCreating()"
      >
        <app-icon name="plus" /> Create workspace
      </button>
    </app-page-header>
    <app-list-toolbar>
      <div class="tt-search">
        <label class="sr-only" for="workspace-search">Find a workspace</label
        ><app-icon name="search" /><input
          id="workspace-search"
          class="tt-input"
          type="search"
          placeholder="Find a workspace"
          [value]="query()"
          (input)="query.set($any($event.target).value)"
        />
      </div>
      <span class="tt-caption"
        >{{ filtered().length }} {{ filtered().length === 1 ? 'workspace' : 'workspaces' }}</span
      >
    </app-list-toolbar>
    <div class="tt-panel">
      <ul class="tt-list">
        @for (space of filtered(); track space.id) {
          <li class="tt-row">
            <span class="tt-monogram">{{ space.name.slice(0, 2).toUpperCase() }}</span>
            <div class="tt-row-main">
              <h2>
                <a [routerLink]="directory.path('/home', space.id)">{{ space.name }}</a>
              </h2>
              <p>{{ space.description || 'A fresh space for your team’s next conversation.' }}</p>
              <div class="tt-meta">
                <span
                  >{{ space.members.length }}
                  {{ space.members.length === 1 ? 'member' : 'members' }}</span
                ><span aria-hidden="true">·</span><span>{{ space.meetings.length }} meetings</span>
                @if (space.id === directory.active().id) {
                  <span class="tt-tag">Current workspace</span>
                }
              </div>
            </div>
            <a
              ttButton="quiet"
              [routerLink]="directory.path('/home', space.id)"
              [attr.aria-label]="'Open ' + space.name"
              >Open <app-icon name="arrow"
            /></a>
          </li>
        }
      </ul>
      @if (!filtered().length) {
        <app-empty-state
          title="No matching workspaces"
          description="Try a different name, or clear your search to see all your workspaces."
          icon="search"
          ><button ttButton="secondary" type="button" (click)="query.set('')">
            Clear search
          </button></app-empty-state
        >
      }
    </div>
    <p class="tt-caption footnote">
      <app-icon name="shield" /> Changes in one workspace stay in that workspace.
    </p>
    @if (creating()) {
      <app-dialog
        title="Create a workspace"
        description="Start with a name. You can add people and integrations later."
        (closed)="creating.set(false)"
      >
        <form class="tt-form" (submit)="create($event)" novalidate>
          <app-form-field fieldId="workspace-name" label="Workspace name" [error]="nameError()">
            <input
              id="workspace-name"
              class="tt-input"
              [formField]="workspaceForm.name"
              autofocus
              placeholder="e.g. Research team"
              [attr.aria-invalid]="!!nameError()"
              [attr.aria-describedby]="nameError() ? 'workspace-name-error' : null"
            />
          </app-form-field>
          <app-form-field
            fieldId="workspace-description"
            label="Description"
            [optional]="true"
            hint="What will this team work on?"
          >
            <textarea
              id="workspace-description"
              class="tt-input"
              [formField]="workspaceForm.description"
              aria-describedby="workspace-description-hint"
            ></textarea>
          </app-form-field>
          <div class="tt-actions">
            <button ttButton type="submit">Create workspace <app-icon name="arrow" /></button
            ><button ttButton="quiet" type="button" (click)="creating.set(false)">Cancel</button>
          </div>
        </form>
      </app-dialog>
    }
  `,
  styles: `
    .footnote {
      display: flex;
      align-items: center;
      gap: 9px;
      margin-top: 24px;
    }
    .footnote app-icon {
      width: 16px;
      height: 16px;
    }
  `,
})
export class WorkspacesPage {
  protected readonly directory = inject(WorkspaceDirectory);
  private readonly router = inject(Router);
  protected readonly query = signal('');
  protected readonly creating = signal(false);
  protected readonly submitted = signal(false);
  protected readonly model = signal({ name: '', description: '' });
  protected readonly workspaceForm = form(this.model, (fields) => {
    required(fields.name, { message: 'Enter a workspace name.' });
    maxLength(fields.name, 80);
    maxLength(fields.description, 500);
  });
  protected readonly nameError = computed(() =>
    this.submitted() && !this.model().name.trim() ? 'Enter a workspace name.' : '',
  );
  protected readonly filtered = computed(() =>
    this.directory
      .workspaces()
      .filter((space) => space.name.toLowerCase().includes(this.query().trim().toLowerCase())),
  );
  protected startCreating(): void {
    this.model.set({ name: '', description: '' });
    this.submitted.set(false);
    this.creating.set(true);
  }
  protected create(event: Event): void {
    event.preventDefault();
    this.submitted.set(true);
    if (!this.model().name.trim()) {
      document.getElementById('workspace-name')?.focus();
      return;
    }
    submit(this.workspaceForm, async () => {
      const space = this.directory.createWorkspace(this.model().name, this.model().description);
      if (space) {
        this.creating.set(false);
        await this.router.navigateByUrl(this.directory.path('/home', space.id));
      }
    });
  }
}
