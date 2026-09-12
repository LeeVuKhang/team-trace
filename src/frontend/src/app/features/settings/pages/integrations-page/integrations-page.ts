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
import { IntegrationProvider } from '../../../../core/state/workspace-models';
import { Button } from '../../../../shared/ui/button';
import { FormField } from '../../../../shared/ui/form-field/form-field';
import { SettingsSection } from '../../../../shared/ui/settings-section/settings-section';
import { Dialog } from '../../../../shared/ui/dialog/dialog';
import { Feedback } from '../../../../shared/ui/feedback/feedback';
import { Icon } from '../../../../shared/icon/icon';
@Component({
  selector: 'app-integrations-page',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [SignalField, Button, FormField, SettingsSection, Dialog, Feedback, Icon],
  template: `
    <app-settings-section
      title="Connected tools"
      description="Keep meeting sources and task destinations close to your team's workflow."
    >
      <div class="provider-list">
        @for (item of providers; track item.id) {
          <button
            class="provider"
            type="button"
            [class.selected]="provider() === item.id"
            [attr.aria-pressed]="provider() === item.id"
            (click)="choose(item.id)"
          >
            <span class="provider-icon"><app-icon [name]="item.icon" /></span
            ><span
              ><strong>{{ item.name }}</strong
              ><small>{{ item.description }}</small
              ><span class="provider-state">{{
                configured(item.id) ? 'Preview configuration saved' : 'Not configured'
              }}</span></span
            ><app-icon name="chevron" />
          </button>
        }
      </div>
      @if (!provider()) {
        <div class="tt-inline-note">
          <app-icon name="link" />
          <p>Select a tool to review its setup. Connections in this workspace are previews.</p>
        </div>
        <div class="tt-actions">
          <button ttButton type="button" (click)="choose('jira')">
            Set up Jira preview <app-icon name="arrow" />
          </button>
        </div>
      }
    </app-settings-section>
    @if (provider(); as current) {
      <app-settings-section
        [title]="current === 'jira' ? 'Jira configuration' : 'Microsoft Teams configuration'"
        [description]="
          current === 'jira'
            ? 'Choose where confirmed tasks would be handed off.'
            : 'Describe the meeting source you would connect.'
        "
      >
        <form class="tt-form" (submit)="save($event)" novalidate>
          <app-form-field
            fieldId="integration-url"
            [label]="current === 'jira' ? 'Site address' : 'Teams address'"
            [error]="urlError()"
            ><input
              id="integration-url"
              class="tt-input"
              type="url"
              [formField]="integrationForm.url"
              [placeholder]="
                current === 'jira'
                  ? 'https://your-team.atlassian.net'
                  : 'https://teams.microsoft.com'
              "
              [attr.aria-invalid]="!!urlError()"
              [attr.aria-describedby]="urlError() ? 'integration-url-error' : null"
          /></app-form-field>
          <app-form-field
            fieldId="integration-destination"
            [label]="current === 'jira' ? 'Project key' : 'Team or channel name'"
            [error]="destinationError()"
            ><input
              id="integration-destination"
              class="tt-input"
              [formField]="integrationForm.destination"
              [placeholder]="current === 'jira' ? 'e.g. TEAM' : 'e.g. Product team'"
              [attr.aria-invalid]="!!destinationError()"
              [attr.aria-describedby]="destinationError() ? 'integration-destination-error' : null"
          /></app-form-field>
          <div class="tt-inline-note">
            <app-icon name="shield" />
            <p>
              This saves a preview configuration only. No credentials are requested and no
              connection is made. Handoff still requires confirmed tasks.
            </p>
          </div>
          <div class="tt-actions">
            <button
              [ttButton]="removing() ? 'secondary' : 'primary'"
              type="submit"
              [disabled]="!dirty()"
            >
              Save preview configuration</button
            ><button ttButton="quiet" type="button" (click)="cancel()">Cancel</button>
          </div>
        </form>
        @if (configured(current)) {
          <button class="remove-link" type="button" (click)="removing.set(true)">
            Remove preview configuration
          </button>
        }
      </app-settings-section>
    }
    <app-feedback [message]="message()" />
    @if (removing()) {
      <app-dialog
        title="Remove this configuration?"
        description="This removes the saved sample setup. No external connection will be changed."
        (closed)="removing.set(false)"
        ><div class="tt-actions">
          <button ttButton="danger" type="button" (click)="remove()">Remove configuration</button
          ><button ttButton="quiet" type="button" (click)="removing.set(false)">
            Keep configuration
          </button>
        </div></app-dialog
      >
    }
  `,
  styles: `
    .provider-list {
      display: grid;
      gap: 12px;
      margin-bottom: 24px;
    }
    .provider {
      display: flex;
      width: 100%;
      align-items: center;
      gap: 13px;
      padding: 18px;
      background: var(--surface);
      border: 1px solid var(--line);
      border-radius: 9px;
      text-align: left;
    }
    .provider.selected {
      border-color: var(--teal);
      background: var(--wash);
    }
    .provider > span:nth-child(2) {
      flex: 1;
      min-width: 0;
    }
    .provider > app-icon {
      width: 16px;
      height: 16px;
      color: var(--muted);
    }
    .provider-icon {
      display: grid;
      width: 39px;
      height: 39px;
      place-items: center;
      border: 1px solid var(--line);
      border-radius: 9px;
      color: var(--teal);
      flex-shrink: 0;
    }
    strong,
    small,
    .provider-state {
      display: block;
    }
    strong {
      font-size: 14px;
    }
    small {
      color: var(--body);
      font-size: 12px;
      margin-top: 4px;
    }
    .provider-state {
      color: var(--muted);
      font-size: 11px;
      margin-top: 9px;
    }
    .remove-link {
      min-height: 44px;
      margin-top: 20px;
      padding: 0;
      background: transparent;
      color: var(--danger);
      font-size: 12px;
      text-decoration: underline;
      text-underline-offset: 4px;
    }
  `,
})
export class IntegrationsPage {
  protected readonly directory = inject(WorkspaceDirectory);
  protected readonly providers = [
    {
      id: 'jira' as const,
      name: 'Jira',
      description: 'Destination for confirmed tasks',
      icon: 'link' as const,
    },
    {
      id: 'teams' as const,
      name: 'Microsoft Teams',
      description: 'Source for meeting transcripts',
      icon: 'meeting' as const,
    },
  ];
  protected readonly provider = linkedSignal<IntegrationProvider | null>(() => {
    this.directory.active().id;
    return null;
  });
  protected readonly model = linkedSignal(() => {
    this.directory.active().id;
    return { url: '', destination: '' };
  });
  private readonly baseline = linkedSignal(() => {
    this.directory.active().id;
    return { url: '', destination: '' };
  });
  protected readonly integrationForm = form(this.model, (fields) => {
    required(fields.url, { message: 'Enter a site address.' });
    maxLength(fields.url, 500);
    required(fields.destination, { message: 'Enter a destination.' });
    maxLength(fields.destination, 100);
  });
  protected readonly dirty = computed(
    () => JSON.stringify(this.model()) !== JSON.stringify(this.baseline()),
  );
  protected readonly message = signal('');
  protected readonly error = signal('');
  protected readonly attempted = signal(false);
  protected readonly removing = signal(false);
  protected readonly urlError = computed(
    () =>
      this.error() ||
      (this.attempted() ? (this.integrationForm.url().errors()[0]?.message ?? '') : ''),
  );
  protected readonly destinationError = computed(() =>
    this.attempted() ? (this.integrationForm.destination().errors()[0]?.message ?? '') : '',
  );
  hasUnsavedChanges(): boolean {
    return this.dirty();
  }
  protected configured(id: IntegrationProvider): boolean {
    return this.directory.active().integrations.some((item) => item.provider === id);
  }
  protected choose(id: IntegrationProvider): void {
    if (this.dirty() && !window.confirm('Discard the unsaved integration changes?')) return;
    const saved = this.directory.active().integrations.find((item) => item.provider === id);
    const model = { url: saved?.url ?? '', destination: saved?.destination ?? '' };
    this.provider.set(id);
    this.model.set(model);
    this.baseline.set(model);
    this.error.set('');
    this.message.set('');
    this.attempted.set(false);
  }
  protected cancel(): void {
    this.model.set(this.baseline());
    this.error.set('');
    this.attempted.set(false);
  }
  protected save(event: Event): void {
    event.preventDefault();
    this.error.set('');
    this.message.set('');
    this.attempted.set(true);
    submit(this.integrationForm, async () => {
      const provider = this.provider();
      if (!provider) return;
      const error = this.directory.saveIntegration({ provider, ...this.model() });
      if (error) {
        this.error.set(error);
        document.getElementById('integration-url')?.focus();
        return;
      }
      this.baseline.set({ ...this.model() });
      this.message.set('Preview configuration saved. No connection was made.');
    });
    if (this.integrationForm().invalid())
      document
        .getElementById(
          this.integrationForm.url().invalid() ? 'integration-url' : 'integration-destination',
        )
        ?.focus();
  }
  protected remove(): void {
    const provider = this.provider();
    if (!provider) return;
    this.directory.removeIntegration(provider);
    this.removing.set(false);
    this.baseline.set({ url: '', destination: '' });
    this.model.set({ url: '', destination: '' });
    this.message.set('Preview configuration removed.');
  }
}
