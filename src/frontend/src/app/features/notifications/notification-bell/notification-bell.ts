import { DatePipe } from '@angular/common';
import { HttpClient } from '@angular/common/http';
import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  ElementRef,
  computed,
  inject,
  signal,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { RouterLink } from '@angular/router';
import { firstValueFrom, switchMap, timeout, timer } from 'rxjs';
import { API_ORIGIN } from '../../../core/auth/auth';
import { CsrfResponse } from '../../../core/auth/auth-models';
import { Icon } from '../../../shared/icon/icon';

export interface NotificationItem {
  id: string;
  workspaceId: string;
  workspaceName: string;
  action: string;
  actorName: string | null;
  meetingId: string | null;
  meetingTitle: string | null;
  outcomeId: string | null;
  occurredAt: string;
  unread: boolean;
}
export interface NotificationFeed {
  unreadCount: number;
  items: NotificationItem[];
}

const labels: Record<string, string> = {
  AnalysisSucceeded: 'AI drafts are ready for review',
  AnalysisFailed: 'Analysis failed',
  HandoffSucceeded: 'Task created in Jira',
  HandoffFailed: 'Jira handoff failed',
  HandoffUnknown: 'Jira handoff needs checking',
  OutlookCalendarSynced: 'Added to your Outlook calendar',
  MeetingCreated: 'scheduled a meeting',
  TranscriptImported: 'added a transcript',
  OutlookMeetingImported: 'imported an Outlook meeting',
  OutcomeConfirmed: 'confirmed an outcome',
  OutcomeRejected: 'rejected a draft',
  InvitationAccepted: 'joined the workspace',
  MemberChanged: 'changed your workspace access',
};

/** Text for one notification: automatic results read on their own, teammate actions start with the name. */
export function notificationText(item: NotificationItem): string {
  const label = labels[item.action] ?? item.action;
  return /^[a-z]/.test(label) ? `${item.actorName || 'A teammate'} ${label}` : label;
}

/** Router link for a notification: the outcome or meeting it is about, else the workspace history. */
export function notificationLink(item: NotificationItem): string[] {
  const root = ['/app/workspaces', item.workspaceId];
  if (item.meetingId && item.outcomeId)
    return [...root, 'meetings', item.meetingId, 'outcomes', item.outcomeId];
  if (item.meetingId) return [...root, 'meetings', item.meetingId];
  return item.action === 'InvitationAccepted' || item.action === 'MemberChanged'
    ? [...root, 'settings', 'members']
    : [...root, 'history'];
}

/** The header bell. It polls a read-only feed; notifications never authorize actions. */
@Component({
  selector: 'app-notification-bell',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [DatePipe, RouterLink, Icon],
  templateUrl: './notification-bell.html',
  styleUrl: './notification-bell.scss',
  host: {
    '(document:click)': 'outside($event)',
    '(document:keydown.escape)': 'open.set(false)',
  },
})
export class NotificationBell {
  private readonly http = inject(HttpClient);
  private readonly origin = inject(API_ORIGIN);
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);
  private readonly destroy = inject(DestroyRef);
  protected readonly open = signal(false);
  protected readonly feed = signal<NotificationFeed>({ unreadCount: 0, items: [] });
  protected readonly unavailable = signal(false);
  protected readonly text = notificationText;
  protected readonly link = notificationLink;
  protected readonly badge = computed(() => {
    const count = this.feed().unreadCount;
    return count > 9 ? '9+' : count ? String(count) : '';
  });

  constructor() {
    timer(0, 60_000)
      .pipe(
        switchMap(() => this.load()),
        takeUntilDestroyed(this.destroy),
      )
      .subscribe();
  }

  protected async toggle(): Promise<void> {
    const opening = !this.open();
    this.open.set(opening);
    if (!opening) return;
    await this.load();
    if (this.feed().unreadCount) await this.markSeen();
  }

  protected outside(event: Event): void {
    if (this.open() && !this.host.nativeElement.contains(event.target as Node))
      this.open.set(false);
  }

  private async load(): Promise<void> {
    try {
      const feed = await firstValueFrom(
        this.http
          .get<NotificationFeed>(this.origin + '/api/notifications', { withCredentials: true })
          .pipe(timeout(15000)),
      );
      this.feed.set(feed);
      this.unavailable.set(false);
    } catch {
      this.unavailable.set(true);
    }
  }

  private async markSeen(): Promise<void> {
    try {
      const csrf = await firstValueFrom(
        this.http.get<CsrfResponse>(this.origin + '/api/auth/csrf', { withCredentials: true }),
      );
      if (csrf.headerName !== 'X-CSRF-Token' || !csrf.token) return;
      await firstValueFrom(
        this.http
          .post(
            this.origin + '/api/notifications/seen',
            {},
            {
              withCredentials: true,
              headers: { [csrf.headerName]: csrf.token },
            },
          )
          .pipe(timeout(15000)),
      );
      // Keep the dots visible while the panel is open; only the badge clears.
      this.feed.update((feed) => ({ ...feed, unreadCount: 0 }));
    } catch {
      // The badge simply stays until the next successful refresh.
    }
  }
}
