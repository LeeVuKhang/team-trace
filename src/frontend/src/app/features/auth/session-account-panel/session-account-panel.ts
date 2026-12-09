import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  computed,
  inject,
  input,
  output,
} from '@angular/core';
import { Router } from '@angular/router';
import { AuthService } from '../../../core/auth/auth';
import { AccountSection, providerLabel } from '../../../core/auth/auth-models';
import { Button } from '../../../shared/ui/button';
import { MicrosoftAccount } from '../../microsoft/microsoft-account';
import { Feedback } from '../../../shared/ui/feedback/feedback';

@Component({
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [Button, Feedback, MicrosoftAccount],
  selector: 'app-session-account-panel',
  styleUrl: './session-account-panel.scss',
  templateUrl: './session-account-panel.html',
})
export class SessionAccountPanel {
  protected readonly auth = inject(AuthService);
  private readonly router = inject(Router);
  private readonly destroyRef = inject(DestroyRef);
  readonly section = input.required<AccountSection>();
  readonly sectionChange = output<AccountSection>();
  protected readonly security = computed(() => this.section() === 'security');
  protected readonly providerLabel = providerLabel;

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
