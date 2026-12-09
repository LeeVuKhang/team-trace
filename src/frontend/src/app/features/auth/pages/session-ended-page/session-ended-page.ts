import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  afterNextRender,
  inject,
} from '@angular/core';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { accountReturnUrl } from '../../../../core/auth/auth-models';
import { Button } from '../../../../shared/ui/button';
import { EmptyState } from '../../../../shared/ui/empty-state/empty-state';

@Component({
  selector: 'app-session-ended-page',
  imports: [Button, EmptyState, RouterLink],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <main id="main" tabindex="-1">
      <app-empty-state
        title="Your session has ended"
        description="Sign in again to return to your work. You’ll be taken to sign in shortly."
        icon="shield"
        appearance="panel"
        [pageHeading]="true"
      >
        <a ttButton routerLink="/login" [queryParams]="loginParams" [replaceUrl]="true">
          Back to sign in
        </a>
      </app-empty-state>
    </main>
  `,
  styles: `
    main {
      display: grid;
      place-items: center;
      min-height: 100dvh;
      padding: 16px;
      background: var(--wash);
    }
    app-empty-state {
      width: min(100%, 480px);
    }
  `,
})
export class SessionEndedPage {
  private readonly router = inject(Router);
  protected readonly loginParams = {
    notice: 'expired',
    returnUrl: accountReturnUrl(inject(ActivatedRoute).snapshot.queryParamMap.get('returnUrl')),
  };

  constructor() {
    afterNextRender(() => document.getElementById('main')?.focus({ preventScroll: true }));
    const redirect = setTimeout(() => {
      void this.router.navigate(['/login'], { queryParams: this.loginParams, replaceUrl: true });
    }, 5000);
    inject(DestroyRef).onDestroy(() => clearTimeout(redirect));
  }
}
