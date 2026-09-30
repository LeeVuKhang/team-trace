import {
  ChangeDetectionStrategy,
  Component,
  HostListener,
  computed,
  inject,
  signal,
} from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { AuthService } from '../../../../core/auth/auth';
import { AuthProvider, accountReturnUrl, providerLabel } from '../../../../core/auth/auth-models';
import { Button } from '../../../../shared/ui/button';
import { Feedback } from '../../../../shared/ui/feedback/feedback';
import { Icon } from '../../../../shared/icon/icon';

@Component({
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [Button, Feedback, Icon, RouterLink],
  selector: 'app-auth-page',
  styleUrl: './auth-page.scss',
  templateUrl: './auth-page.html',
})
export class AuthPage {
  protected readonly auth = inject(AuthService);
  private readonly route = inject(ActivatedRoute);
  private readonly query = toSignal(this.route.queryParamMap, {
    initialValue: this.route.snapshot.queryParamMap,
  });
  protected readonly providers = signal<AuthProvider[]>([]);
  protected readonly selected = signal('');
  protected readonly loading = signal(true);
  protected readonly providerError = signal('');
  protected readonly navigating = signal(false);
  protected readonly providerLabel = providerLabel;
  protected readonly returnUrl = computed(() => accountReturnUrl(this.query().get('returnUrl')));
  protected readonly notice = computed(() => {
    switch (this.query().get('notice')) {
      case 'registration':
        return 'Use Microsoft or Google to sign in. TeamTrace does not create password accounts.';
      case 'password':
        return 'Manage your password with Microsoft or Google, then return here to sign in.';
      case 'signed-out':
        return 'You have signed out of TeamTrace on this browser.';
      case 'expired':
        return 'Your session has ended. Sign in again to view your account.';
      default:
        return '';
    }
  });
  protected readonly callbackError = computed(() => {
    switch (this.query().get('error')) {
      case 'cancelled':
        return 'Sign-in was cancelled. You can try again when you are ready.';
      case 'failed':
        return 'Sign-in could not be completed. Please try again.';
      default:
        return '';
    }
  });

  constructor() {
    void this.loadProviders();
    if (['unknown', 'authenticated'].includes(this.auth.session().status))
      void this.auth.refreshSession();
  }

  @HostListener('window:pageshow', ['$event'])
  protected onPageShow(event: PageTransitionEvent): void {
    if (!event.persisted) return;
    // Back from the provider can restore the page, including its old busy state.
    this.navigating.set(false);
    void this.loadProviders();
    void this.auth.refreshSession();
  }

  protected async loadProviders(): Promise<void> {
    this.loading.set(true);
    this.providerError.set('');
    this.selected.set('');
    try {
      const providers = await this.auth.providers();
      this.providers.set(providers);
      if (providers.length === 1) this.selected.set(providers[0].id);
    } catch {
      this.providers.set([]);
      this.providerError.set(
        'Could not load sign-in options. Check your connection and try again.',
      );
    } finally {
      this.loading.set(false);
    }
  }

  protected signIn(event: Event): void {
    event.preventDefault();
    if (this.navigating()) return;
    const provider = this.providers().find((item) => item.id === this.selected());
    if (!provider) return;
    this.navigating.set(true);
    try {
      this.auth.signIn(provider, this.returnUrl());
    } catch {
      this.navigating.set(false);
      this.providerError.set('Could not open sign-in. Please reload this page and try again.');
    }
  }
}
