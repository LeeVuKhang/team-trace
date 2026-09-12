import {
  ChangeDetectionStrategy,
  Component,
  computed,
  inject,
  linkedSignal,
  signal,
} from '@angular/core';
import {
  FormField as SignalField,
  form,
  required,
  maxLength,
  submit,
} from '@angular/forms/signals';
import { WorkspaceDirectory } from '../../../../core/state/workspace-directory';
import { Button } from '../../../../shared/ui/button';
import { FormField } from '../../../../shared/ui/form-field/form-field';
import { SettingsSection } from '../../../../shared/ui/settings-section/settings-section';
import { Feedback } from '../../../../shared/ui/feedback/feedback';
@Component({
  selector: 'app-general-settings-page',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [SignalField, Button, FormField, SettingsSection, Feedback],
  template: `
    <app-settings-section
      title="Workspace details"
      description="Help people recognize this workspace and understand what it is for."
    >
      <form class="tt-form" (submit)="save($event)" novalidate>
        <app-form-field fieldId="general-name" label="Workspace name" [error]="nameError()"
          ><input
            id="general-name"
            class="tt-input"
            [formField]="settingsForm.name"
            [attr.aria-invalid]="!!nameError()"
            [attr.aria-describedby]="nameError() ? 'general-name-error' : null"
        /></app-form-field>
        <app-form-field
          fieldId="general-description"
          label="Description"
          [optional]="true"
          hint="A short description of your team’s work."
        >
          <textarea
            id="general-description"
            class="tt-input"
            [formField]="settingsForm.description"
            aria-describedby="general-description-hint"
          ></textarea>
        </app-form-field>
        <p class="tt-caption">
          Workspace ID <code>{{ directory.active().id }}</code>
        </p>
        <div class="tt-actions">
          <button ttButton type="submit" [disabled]="!dirty()">Save changes</button>
          @if (dirty()) {
            <button ttButton="quiet" type="button" (click)="reset()">Cancel</button
            ><span class="tt-caption" role="status">Unsaved changes</span>
          }
        </div>
      </form>
      <app-feedback [message]="message()" />
    </app-settings-section>
    <p class="tt-caption">Changes are saved in this browser tab’s sample workspace.</p>
  `,
  styles: `
    code {
      display: block;
      overflow-wrap: anywhere;
      margin-top: 5px;
      color: var(--body);
      font-size: 12px;
    }
    .tt-actions {
      margin-top: 0;
    }
  `,
})
export class GeneralSettingsPage {
  protected readonly directory = inject(WorkspaceDirectory);
  private readonly saved = computed(() => ({
    name: this.directory.active().name,
    description: this.directory.active().description,
  }));
  protected readonly model = linkedSignal(() => this.saved());
  protected readonly message = signal('');
  protected readonly attempted = signal(false);
  protected readonly settingsForm = form(this.model, (fields) => {
    required(fields.name);
    maxLength(fields.name, 80);
    maxLength(fields.description, 500);
  });
  protected readonly dirty = computed(
    () => JSON.stringify(this.model()) !== JSON.stringify(this.saved()),
  );
  protected readonly nameError = computed(() =>
    this.attempted() && !this.model().name.trim() ? 'Enter a workspace name.' : '',
  );
  hasUnsavedChanges(): boolean {
    return this.dirty();
  }
  protected reset(): void {
    this.model.set(this.saved());
    this.message.set('');
    this.attempted.set(false);
  }
  protected save(event: Event): void {
    event.preventDefault();
    this.attempted.set(true);
    this.message.set('');
    if (!this.model().name.trim()) {
      document.getElementById('general-name')?.focus();
      return;
    }
    submit(this.settingsForm, async () => {
      if (this.directory.saveGeneral(this.model().name, this.model().description))
        this.message.set('Workspace details saved.');
    });
  }
}
