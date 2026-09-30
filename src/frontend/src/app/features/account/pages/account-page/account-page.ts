import {
  ChangeDetectionStrategy,
  Component,
  computed,
  inject,
  linkedSignal,
  signal,
} from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRoute, RouterLink } from '@angular/router';
import {
  FormField as SignalField,
  form,
  required,
  email,
  maxLength,
  submit,
} from '@angular/forms/signals';
import { WorkspaceDirectory } from '../../../../core/state/workspace-directory';
import { Button } from '../../../../shared/ui/button';
import { FormField } from '../../../../shared/ui/form-field/form-field';
import { SettingsSection } from '../../../../shared/ui/settings-section/settings-section';
import { Feedback } from '../../../../shared/ui/feedback/feedback';
import { Icon } from '../../../../shared/icon/icon';
@Component({
  selector: 'app-account-page',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [RouterLink, SignalField, Button, FormField, SettingsSection, Feedback, Icon],
  template: `
    @switch (mode()) {
      @case ('profile') {
        <app-settings-section
          title="Your profile"
          description="The details your teammates see alongside your work."
        >
          <div class="profile-summary">
            <span class="profile-avatar">{{ initials() }}</span>
            <div>
              <strong>{{ model().name || 'Your name' }}</strong>
              <p>Personal profile · all workspaces</p>
            </div>
          </div>
          <form class="tt-form" (submit)="saveProfile($event)" novalidate>
            <app-form-field fieldId="profile-name" label="Display name" [error]="fieldError('name')"
              ><input
                id="profile-name"
                class="tt-input"
                autocomplete="name"
                [formField]="profileForm.name"
                [attr.aria-invalid]="!!fieldError('name')"
                [attr.aria-describedby]="fieldError('name') ? 'profile-name-error' : null"
            /></app-form-field>
            <app-form-field
              fieldId="profile-email"
              label="Email address"
              hint="This changes your sample profile only, not a sign-in address."
              [error]="fieldError('email')"
              ><input
                id="profile-email"
                class="tt-input"
                type="email"
                autocomplete="email"
                [formField]="profileForm.email"
                [attr.aria-invalid]="!!fieldError('email')"
                [attr.aria-describedby]="
                  fieldError('email') ? 'profile-email-error' : 'profile-email-hint'
                "
            /></app-form-field>
            <app-form-field fieldId="profile-job" label="Job title" [optional]="true"
              ><input
                id="profile-job"
                class="tt-input"
                autocomplete="organization-title"
                [formField]="profileForm.jobTitle"
            /></app-form-field>
            <app-form-field fieldId="profile-bio" label="About you" [optional]="true">
              <textarea id="profile-bio" class="tt-input" [formField]="profileForm.bio"></textarea>
            </app-form-field>
            <div class="tt-actions">
              <button ttButton type="submit" [disabled]="!profileDirty()">Save changes</button>
              @if (profileDirty()) {
                <button ttButton="quiet" type="button" (click)="reset()">Cancel</button
                ><span class="tt-caption" role="status">Unsaved changes</span>
              }
            </div>
          </form>
        </app-settings-section>
      }
      @case ('notifications') {
        <app-settings-section
          title="Notification preferences"
          description="Choose what appears in your in-app notification list. These preferences apply across your workspaces."
        >
          <form (submit)="savePreferences($event)">
            <label class="tt-toggle-row"
              ><span
                ><strong>Ready for review</strong
                ><small>When sample meeting outcomes are ready for someone to review.</small></span
              ><input
                type="checkbox"
                [checked]="preferences().review"
                (change)="setPreference('review', $any($event.target).checked)"
            /></label>
            <label class="tt-toggle-row"
              ><span
                ><strong>Review and handoff activity</strong
                ><small
                  >When an outcome is edited, confirmed, rejected, or a handoff preview is
                  copied.</small
                ></span
              ><input
                type="checkbox"
                [checked]="preferences().activity"
                (change)="setPreference('activity', $any($event.target).checked)"
            /></label>
            <p class="tt-caption">
              Preferences affect new sample notifications. Existing notifications stay in your list.
              Email and push delivery are not connected.
            </p>
            <div class="tt-actions">
              <button ttButton type="submit" [disabled]="!preferencesDirty()">
                Save preferences
              </button>
              @if (preferencesDirty()) {
                <button ttButton="quiet" type="button" (click)="reset()">Cancel</button
                ><span class="tt-caption" role="status">Unsaved changes</span>
              }
            </div>
          </form>
        </app-settings-section>
      }
      @case ('security') {
        <app-settings-section
          title="Account security"
          description="A clear view of what is available in this preview."
        >
          <div class="security-status">
            <span class="tt-monogram"><app-icon name="shield" /></span>
            <div>
              <strong>Sample session</strong>
              <p>This demo profile is separate from your sign-in account.</p>
            </div>
          </div>
          <dl>
            <div>
              <dt>Sign-in</dt>
              <dd>No sign-in is required for sample workspaces</dd>
            </div>
            <div>
              <dt>Password changes</dt>
              <dd>Managed by Microsoft or Google for real accounts</dd>
            </div>
            <div>
              <dt>Active sessions</dt>
              <dd>This sample profile has no server session</dd>
            </div>
          </dl>
          <div class="tt-inline-note">
            <app-icon name="shield" />
            <p>
              Sample profile settings stay in this browser tab. No passwords or integration tokens
              are saved.
            </p>
          </div>
          <div class="tt-actions">
            <a ttButton [routerLink]="directory.path('/home')"
              >Back to workspace <app-icon name="arrow" /></a
            ><a ttButton="quiet" routerLink="/account/security">View sign-in account</a>
          </div>
        </app-settings-section>
      }
    }
    <app-feedback [message]="message()" />
  `,
  styles: `
    .profile-summary,
    .security-status {
      display: flex;
      align-items: center;
      gap: 17px;
      margin-bottom: 30px;
    }
    .profile-avatar {
      display: grid;
      place-items: center;
      width: 62px;
      height: 62px;
      border-radius: 50%;
      background: var(--tint);
      color: var(--teal);
      font: 700 21px var(--heading);
      flex-shrink: 0;
    }
    .profile-summary strong,
    .security-status strong {
      font-size: 16px;
      overflow-wrap: anywhere;
    }
    .profile-summary p,
    .security-status p {
      margin: 5px 0 0;
      color: var(--muted);
      font-size: 12px;
    }
    dl {
      margin: 0 0 28px;
    }
    dl > div {
      padding: 16px 0;
      border-top: 1px solid var(--line);
    }
    dt {
      font-size: 13px;
      font-weight: 600;
    }
    dd {
      margin: 5px 0 0;
      color: var(--body);
      font-size: 13px;
    }
  `,
})
export class AccountPage {
  protected readonly directory = inject(WorkspaceDirectory);
  private readonly route = inject(ActivatedRoute);
  private readonly data = toSignal(this.route.data, { initialValue: this.route.snapshot.data });
  protected readonly mode = computed(
    () => this.data()['mode'] as 'profile' | 'notifications' | 'security',
  );
  protected readonly model = linkedSignal(() => ({ ...this.directory.profile() }));
  protected readonly preferences = linkedSignal(() => ({ ...this.directory.preferences() }));
  protected readonly profileForm = form(this.model, (fields) => {
    required(fields.name, { message: 'Enter a display name.' });
    maxLength(fields.name, 80);
    required(fields.email, { message: 'Enter an email address.' });
    email(fields.email, { message: 'Enter a valid email address.' });
    maxLength(fields.email, 254);
    maxLength(fields.jobTitle, 100);
    maxLength(fields.bio, 500);
  });
  protected readonly attempted = signal(false);
  protected readonly message = linkedSignal(() => {
    this.mode();
    return '';
  });
  protected readonly profileDirty = computed(
    () => JSON.stringify(this.model()) !== JSON.stringify(this.directory.profile()),
  );
  protected readonly preferencesDirty = computed(
    () => JSON.stringify(this.preferences()) !== JSON.stringify(this.directory.preferences()),
  );
  protected readonly initials = computed(
    () =>
      this.model()
        .name.trim()
        .split(/\s+/)
        .filter(Boolean)
        .map((word) => word[0])
        .slice(0, 2)
        .join('')
        .toUpperCase() || 'ME',
  );
  hasUnsavedChanges(): boolean {
    return this.mode() === 'profile'
      ? this.profileDirty()
      : this.mode() === 'notifications'
        ? this.preferencesDirty()
        : false;
  }
  protected fieldError(key: 'name' | 'email'): string {
    if (!this.attempted()) return '';
    if (key === 'name' && !this.model().name.trim()) return 'Enter a display name.';
    return this.profileForm[key]().errors()[0]?.message ?? '';
  }
  protected setPreference(key: 'review' | 'activity', value: boolean): void {
    this.preferences.update((settings) => ({ ...settings, [key]: value }));
  }
  protected reset(): void {
    this.model.set({ ...this.directory.profile() });
    this.preferences.set({ ...this.directory.preferences() });
    this.attempted.set(false);
    this.message.set('');
  }
  protected saveProfile(event: Event): void {
    event.preventDefault();
    this.attempted.set(true);
    this.message.set('');
    if (!this.model().name.trim()) {
      document.getElementById('profile-name')?.focus();
      return;
    }
    submit(this.profileForm, async () => {
      if (this.directory.saveProfile(this.model()))
        this.message.set('Profile saved across your sample workspaces.');
    });
    if (this.profileForm().invalid())
      document
        .getElementById(this.profileForm.name().invalid() ? 'profile-name' : 'profile-email')
        ?.focus();
  }
  protected savePreferences(event: Event): void {
    event.preventDefault();
    this.directory.savePreferences(this.preferences());
    this.message.set('Notification preferences saved.');
  }
}
