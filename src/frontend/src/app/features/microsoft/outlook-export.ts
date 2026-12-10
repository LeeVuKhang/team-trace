import { HttpErrorResponse } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, inject, input, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { Button } from '../../shared/ui/button';
import { Dialog } from '../../shared/ui/dialog/dialog';
import { Feedback } from '../../shared/ui/feedback/feedback';
import { MicrosoftApi, microsoftError } from './microsoft-api';

type Kind = 'draft' | 'event';
interface Preview {
  kind: Kind;
  workspace: string;
  destination: string;
  account: string;
  title: string;
  body: string;
  tenantId: string;
  timeZone: string;
  ticket: string;
}

@Component({
  selector: 'app-outlook-export',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [Button, Dialog, Feedback, FormsModule, RouterLink],
  templateUrl: './outlook-export.html',
  styleUrl: './outlook-controls.scss',
})
export class OutlookExport {
  readonly meetingPath = input.required<string>();
  private readonly api = inject(MicrosoftApi);
  protected readonly open = signal(false);
  protected readonly busy = signal(false);
  protected readonly unknown = signal(false);
  protected readonly error = signal('');
  protected readonly success = signal('');
  protected readonly preview = signal<Preview | null>(null);
  protected title = '';
  protected body = '';
  protected recipients = '';
  protected zone = '';
  protected start = '';
  protected end = '';

  protected async prepare(kind: Kind): Promise<void> {
    if (this.busy() || this.unknown()) return;
    this.open.set(true);
    this.error.set('');
    this.success.set('');
    this.preview.set(null);
    this.busy.set(true);
    const path = this.meetingPath();
    try {
      const preview = await this.api.write<Preview>('/api/workspaces' + path + '/outlook/preview', {
        kind,
      });
      if (path !== this.meetingPath()) return;
      this.title =
        kind === 'draft'
          ? preview.title
          : preview.title.replace(/^Meeting results: /, 'Follow-up: ');
      this.body = kind === 'draft' ? preview.body : '';
      this.recipients = '';
      this.zone = preview.timeZone;
      this.start = '';
      this.end = '';
      this.preview.set(preview);
    } catch (error) {
      this.error.set(microsoftError(error));
    } finally {
      this.busy.set(false);
    }
  }

  protected async save(preview: Preview): Promise<void> {
    if (this.busy() || this.unknown() || this.success() || preview !== this.preview()) return;
    this.busy.set(true);
    this.error.set('');
    const path = this.meetingPath();
    const edit =
      preview.kind === 'draft'
        ? {
            title: this.title,
            body: this.body,
            recipients: this.recipients
              .split(',')
              .map((item) => item.trim())
              .filter(Boolean),
          }
        : { title: this.title, startsAt: this.start, endsAt: this.end, timeZone: this.zone.trim() };
    try {
      const result = await this.api.write<{ status: string; code?: string }>(
        '/api/workspaces' + path + '/outlook/export',
        {
          ticket: preview.ticket,
          edit,
        },
      );
      if (path !== this.meetingPath()) return;
      if (result.status === 'saved') {
        this.success.set(
          preview.kind === 'draft'
            ? 'Saved to your Outlook Drafts.'
            : 'Added to your personal Outlook calendar.',
        );
      } else if (result.status === 'rejected') {
        this.error.set(microsoftError(result.code));
      } else {
        this.uncertain();
      }
    } catch (error) {
      if (error instanceof HttpErrorResponse && error.status >= 400 && error.status < 500) {
        this.error.set(microsoftError(error));
      } else {
        this.uncertain();
      }
    } finally {
      this.busy.set(false);
    }
  }

  protected close(): void {
    if (!this.busy()) this.open.set(false);
  }

  private uncertain(): void {
    this.unknown.set(true);
    this.error.set(microsoftError('MicrosoftWriteUnknown'));
  }
}
