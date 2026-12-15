import { DatePipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, DOCUMENT, inject, signal } from '@angular/core';
import { Router, RouterLink } from '@angular/router';
import { AuthService } from '../../../core/auth/auth';
import { Icon } from '../../../shared/icon/icon';
import { Button } from '../../../shared/ui/button';
import { Feedback } from '../../../shared/ui/feedback/feedback';
import { InvitationPreview, PeopleApi, peopleError } from '../people-api';

/** Session key that carries an invite token across the sign-in redirect; it is removed once used. */
export const pendingInvitationKey = 'teamtrace.pendingInvitation';
const tokenPattern = /^[A-Za-z0-9_-]{43}$/;

@Component({
  selector: 'app-invitation-page',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [DatePipe, RouterLink, Icon, Button, Feedback],
  templateUrl: './invitation-page.html',
  styleUrl: './invitation-page.scss',
})
export class InvitationPage {
  private readonly api = inject(PeopleApi);
  private readonly auth = inject(AuthService);
  private readonly router = inject(Router);
  private readonly document = inject(DOCUMENT);
  private token = '';

  protected readonly state = signal<'loading' | 'signin' | 'ready' | 'invalid'>('loading');
  protected readonly preview = signal<InvitationPreview | null>(null);
  protected readonly error = signal('');
  protected readonly busy = signal(false);

  constructor() {
    void this.start();
  }

  private async start(): Promise<void> {
    const storage = this.document.defaultView?.sessionStorage;
    const fromLink = decodeURIComponent(this.document.location.hash.slice(1));
    if (tokenPattern.test(fromLink)) {
      storage?.setItem(pendingInvitationKey, fromLink);
      // Drop the secret from the address bar and browser history.
      this.document.defaultView?.history.replaceState(null, '', this.document.location.pathname);
    }
    this.token = storage?.getItem(pendingInvitationKey) ?? '';
    if (!tokenPattern.test(this.token)) {
      this.state.set('invalid');
      this.error.set(
        'This invitation link is incomplete. Open the full link from your invitation.',
      );
      return;
    }
    const session = await this.auth.refreshSession();
    if (session.status !== 'authenticated') {
      this.state.set('signin');
      return;
    }
    try {
      this.preview.set(await this.api.preview(this.token));
      this.state.set('ready');
    } catch (error) {
      this.state.set('invalid');
      this.error.set(peopleError(error));
    }
  }

  protected async accept(): Promise<void> {
    if (this.busy()) return;
    this.busy.set(true);
    this.error.set('');
    try {
      const { workspaceId } = await this.api.accept(this.token);
      this.document.defaultView?.sessionStorage.removeItem(pendingInvitationKey);
      await this.router.navigate(['/app/workspaces', workspaceId, 'home']);
    } catch (error) {
      this.error.set(peopleError(error));
    } finally {
      this.busy.set(false);
    }
  }

  protected forget(): void {
    this.document.defaultView?.sessionStorage.removeItem(pendingInvitationKey);
  }
}
