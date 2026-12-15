import { ChangeDetectionStrategy, Component, DestroyRef, inject, signal } from '@angular/core';
import { ActivatedRoute } from '@angular/router';
import { Button } from '../../shared/ui/button';
import { Feedback } from '../../shared/ui/feedback/feedback';
import {
  MicrosoftAccountStatus,
  MicrosoftApi,
  calendarRead,
  calendarWrite,
  draftWrite,
  hasScope,
  microsoftError,
} from './microsoft-api';

@Component({
  selector: 'app-microsoft-account',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [Button, Feedback],
  templateUrl: './microsoft-account.html',
  styleUrl: './microsoft-account.scss',
})
export class MicrosoftAccount {
  private readonly api = inject(MicrosoftApi);
  private readonly destroy = inject(DestroyRef);
  protected readonly status = signal<MicrosoftAccountStatus | null>(null);
  protected readonly busy = signal(false);
  protected readonly error = signal('');
  protected readonly hasScope = hasScope;
  protected readonly permissions = [
    { id: calendarRead, name: 'Read calendar events' },
    { id: calendarWrite, name: 'Create calendar follow-ups' },
    { id: draftWrite, name: 'Save Outlook email drafts' },
  ];
  protected readonly callback = inject(ActivatedRoute).snapshot.queryParamMap.get('microsoft');

  constructor() {
    void this.load();
  }

  protected async load(): Promise<void> {
    this.error.set('');
    try {
      const account = await this.api.account();
      if (!this.destroy.destroyed) this.status.set(account);
    } catch (error) {
      if (!this.destroy.destroyed) this.error.set(microsoftError(error));
    }
  }

  protected async consent(scope: string): Promise<void> {
    if (this.busy()) return;
    this.busy.set(true);
    this.error.set('');
    try {
      await this.api.consent(scope);
    } catch (error) {
      this.error.set(microsoftError(error));
      this.busy.set(false);
    }
  }

  protected readonly canWrite = (account: MicrosoftAccountStatus) =>
    account.status === 'connected' && !!account.scopes?.includes(calendarWrite);

  protected async setCalendarSync(enabled: boolean): Promise<void> {
    if (this.busy()) return;
    this.busy.set(true);
    this.error.set('');
    try {
      const account = await this.api.setCalendarSync(enabled);
      if (!this.destroy.destroyed) this.status.set(account);
    } catch (error) {
      if (!this.destroy.destroyed) this.error.set(microsoftError(error));
    } finally {
      this.busy.set(false);
    }
  }

  protected async disconnect(): Promise<void> {
    if (this.busy()) return;
    this.busy.set(true);
    try {
      await this.api.disconnect();
      await this.load();
    } catch (error) {
      this.error.set(microsoftError(error));
    } finally {
      this.busy.set(false);
    }
  }
}
