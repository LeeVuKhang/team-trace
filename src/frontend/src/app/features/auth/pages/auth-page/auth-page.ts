import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import {
  FormField,
  email,
  form,
  maxLength,
  validate,
  required,
  submit,
} from '@angular/forms/signals';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { SampleWorkspace } from '../../../../core/state/sample-workspace';
import { Icon } from '../../../../shared/icon/icon';
import { Feedback } from '../../../../shared/ui/feedback/feedback';
import { FormField as UiFormField } from '../../../../shared/ui/form-field/form-field';
import { Button } from '../../../../shared/ui/button';

type AuthMode = 'login' | 'signup' | 'forgot-password' | 'signup-ready' | 'reset-ready';

@Component({
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [Feedback, UiFormField, Button, FormField, Icon, RouterLink],
  selector: 'app-auth-page',
  styleUrl: './auth-page.scss',
  templateUrl: './auth-page.html',
})
export class AuthPage {
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  protected readonly workspace = inject(SampleWorkspace);
  private readonly routeData = toSignal(this.route.data, {
    initialValue: this.route.snapshot.data,
  });

  protected readonly mode = computed(() => this.routeData()['mode'] as AuthMode);
  protected readonly isSignup = computed(
    () => this.mode() === 'signup' || this.mode() === 'signup-ready',
  );
  protected readonly isReady = computed(
    () => this.mode() === 'signup-ready' || this.mode() === 'reset-ready',
  );
  protected readonly model = signal({ name: '', email: '', password: '' });
  protected readonly authForm = form(this.model, (field) => {
    required(field.email, { message: 'Enter your email address.' });
    email(field.email, { message: 'Enter a valid email address, like you@company.com.' });
    maxLength(field.email, 254, { message: 'Use an email address shorter than 255 characters.' });
    required(field.name, {
      message: 'Enter your name.',
      when: () => this.mode() === 'signup',
    });
    maxLength(field.name, 80, { message: 'Use a name shorter than 81 characters.' });
    required(field.password, {
      message: 'Enter your password.',
      when: () => this.mode() === 'signup' || this.mode() === 'login',
    });
    validate(field.password, ({ value }) => {
      if (this.mode() === 'signup' && value().length > 0 && value().length < 8) {
        return { kind: 'minLength', message: 'Use at least 8 characters for your password.' };
      }
      return undefined;
    });
  });

  protected readonly submitted = signal(false);
  protected readonly busy = signal(false);
  protected readonly showPassword = signal(false);
  protected readonly invalidFields = computed(() => {
    const fields: Array<{ id: string; message: string }> = [];
    const add = (id: string, errors: readonly { message?: string }[]) => {
      if (errors.length) fields.push({ id, message: errors[0].message ?? 'Check this field.' });
    };

    if (this.mode() === 'signup') add('auth-name', this.authForm.name().errors());
    add('auth-email', this.authForm.email().errors());
    if (this.mode() !== 'forgot-password') {
      add('auth-password', this.authForm.password().errors());
    }
    return fields;
  });

  protected togglePassword(): void {
    this.showPassword.update((visible) => !visible);
  }

  protected onSubmit(): void {
    this.submitted.set(true);
    submit(this.authForm, async () => {
      this.busy.set(true);
      if (this.mode() === 'signup') this.workspace.setAuthPreviewName(this.model().name);
      await new Promise((resolve) => setTimeout(resolve, 300));

      const destination =
        this.mode() === 'signup'
          ? '/signup-ready'
          : this.mode() === 'forgot-password'
            ? '/reset-ready'
            : this.workspace.path('/home');
      await this.router.navigateByUrl(destination);
      this.model.set({ name: '', email: '', password: '' });
      this.busy.set(false);
    });

    if (this.authForm().invalid()) {
      queueMicrotask(() => {
        const target =
          this.invalidFields().length > 1
            ? document.querySelector<HTMLElement>('.auth-error-summary')
            : document.getElementById(this.invalidFields()[0]?.id ?? '');
        target?.focus();
      });
    }
  }
}
