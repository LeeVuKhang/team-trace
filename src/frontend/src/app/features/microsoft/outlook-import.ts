import { DatePipe } from '@angular/common';
import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  inject,
  input,
  output,
  signal,
} from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { Button } from '../../shared/ui/button';
import { Dialog } from '../../shared/ui/dialog/dialog';
import { Feedback } from '../../shared/ui/feedback/feedback';
import {
  MicrosoftAccountStatus,
  MicrosoftApi,
  calendarRead,
  hasScope,
  microsoftError,
} from './microsoft-api';

interface Occurrence {
  subject: string;
  startsAt: string;
  endsAt: string;
  teamsJoinUrl?: string;
  selection: string;
}
interface CalendarPage {
  events: Occurrence[];
  nextCursor?: string;
}
const localDate = (value: Date) =>
  [value.getFullYear(), value.getMonth() + 1, value.getDate()]
    .map((part) => String(part).padStart(2, '0'))
    .join('-');

@Component({
  selector: 'app-outlook-import',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [Button, DatePipe, Dialog, Feedback, FormsModule, RouterLink],
  templateUrl: './outlook-import.html',
  styleUrl: './outlook-controls.scss',
})
export class OutlookImport {
  readonly workspacePath = input.required<string>();
  readonly workspaceName = input.required<string>();
  readonly closed = output();
  readonly imported = output<string>();
  private readonly api = inject(MicrosoftApi);
  private readonly destroy = inject(DestroyRef);
  protected readonly busy = signal(false);
  protected readonly error = signal('');
  protected readonly account = signal<MicrosoftAccountStatus | null>(null);
  protected readonly page = signal<CalendarPage | null>(null);
  protected readonly selected = signal<Occurrence | null>(null);
  protected readonly zone = Intl.DateTimeFormat().resolvedOptions().timeZone;
  protected readonly canRead = () => hasScope(this.account(), calendarRead);
  protected from = localDate(new Date());
  protected until = localDate(new Date(Date.now() + 7 * 86400000));

  constructor() {
    void this.check();
  }

  protected async check(): Promise<void> {
    this.error.set('');
    try {
      this.account.set(await this.api.account());
    } catch (error) {
      this.error.set(microsoftError(error));
    }
  }

  protected reset(): void {
    this.selected.set(null);
    this.page.set(null);
  }

  protected async browse(cursor?: string): Promise<void> {
    if (this.busy() || !this.canRead()) return;
    const begin = new Date(this.from + 'T00:00');
    const finish = new Date(this.until + 'T00:00');
    finish.setDate(finish.getDate() + 1);
    if (!Number.isFinite(+begin) || !Number.isFinite(+finish) || finish <= begin) {
      this.error.set('Choose an end date on or after the start date.');
      return;
    }
    const query = new URLSearchParams({ start: begin.toISOString(), end: finish.toISOString() });
    if (cursor) query.set('cursor', cursor);
    const workspace = this.workspacePath();
    this.busy.set(true);
    this.error.set('');
    this.selected.set(null);
    try {
      const page = await this.api.read<CalendarPage>(
        '/api/workspaces' + workspace + '/outlook/events?' + query,
      );
      if (!this.destroy.destroyed && workspace === this.workspacePath()) this.page.set(page);
    } catch (error) {
      this.error.set(microsoftError(error));
    } finally {
      this.busy.set(false);
    }
  }

  protected async save(item: Occurrence): Promise<void> {
    if (this.busy() || item !== this.selected()) return;
    const workspace = this.workspacePath();
    this.busy.set(true);
    this.error.set('');
    try {
      const result = await this.api.write<{ meetingId: string }>(
        '/api/workspaces' + workspace + '/outlook/import',
        {
          selection: item.selection,
          timeZone: this.zone,
        },
      );
      if (!this.destroy.destroyed && workspace === this.workspacePath())
        this.imported.emit(result.meetingId);
    } catch (error) {
      this.error.set(microsoftError(error));
    } finally {
      this.busy.set(false);
    }
  }
}
