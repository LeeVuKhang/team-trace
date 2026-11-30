import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  HostListener,
  computed,
  inject,
  input,
  signal,
} from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRoute, Router, RouterLink, RouterLinkActive } from '@angular/router';
import { AuthService } from '../../../../core/auth/auth';
import { accountReturnUrl, providerLabel } from '../../../../core/auth/auth-models';
import { Button } from '../../../../shared/ui/button';
import { Feedback } from '../../../../shared/ui/feedback/feedback';
import { PageHeader } from '../../../../shared/ui/page-header/page-header';

@Component({
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [RouterLink, RouterLinkActive, Button, Feedback, PageHeader],
  selector: 'app-session-account-page',
  styleUrl: './session-account-page.scss',
  templateUrl: './session-account-page.html',
})
export class SessionAccountPage {
  protected readonly auth = inject(AuthService);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly destroyRef = inject(DestroyRef);
  private readonly data = toSignal(this.route.data, { initialValue: this.route.snapshot.data });
  readonly embedded = input(false);
  protected readonly panelSection = signal<'profile' | 'security'>('profile');
  protected readonly security = computed(() =>
    this.embedded() ? this.panelSection() === 'security' : this.data()['mode'] === 'security',
  );
  protected readonly providerLabel = providerLabel;

  @HostListener('window:focus')
  protected onFocus(): void {
    void this.checkSession();
  }

  @HostListener('document:visibilitychange')
  protected onVisibility(): void {
    if (document.visibilityState === 'visible') void this.checkSession();
  }

  protected async checkSession(): Promise<void> {
    if (this.auth.signingOut()) return;
    const session = await this.auth.refreshSession();
    if (!this.destroyRef.destroyed && session.status === 'anonymous') {
      await this.router.navigate(['/login'], {
        queryParams: {
          notice: 'expired',
          returnUrl: accountReturnUrl(this.router.url),
        },
        replaceUrl: true,
      });
    }
  }

  protected async signOut(): Promise<void> {
    if (await this.auth.signOut()) {
      if (!this.destroyRef.destroyed)
        await this.router.navigate(['/login'], {
          queryParams: { notice: 'signed-out' },
          replaceUrl: true,
        });
    }
  }
}
