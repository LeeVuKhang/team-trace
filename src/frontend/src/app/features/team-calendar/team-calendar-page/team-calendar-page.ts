import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  computed,
  inject,
  signal,
} from '@angular/core';
import { DatePipe } from '@angular/common';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { Subscription } from 'rxjs';
import { Button } from '../../../shared/ui/button';
import { Feedback } from '../../../shared/ui/feedback/feedback';
import { PageHeader } from '../../../shared/ui/page-header/page-header';
import { WorkspaceSession } from '../../../core/state/workspace-session';
import { ReviewApi, reviewError } from '../../persisted-review/review-api';

export interface TeamCalendarItem {
  kind: 'meeting' | 'task';
  id: string;
  meetingId: string;
  title: string;
  meetingTitle: string;
  startsAt: string | null;
  dueDate: string | null;
  timeZone: string;
  ownerName: string | null;
  assignedToMe: boolean;
  teamsJoinUrl: string | null;
  outlookStatus: string | null;
  outlookLink: string | null;
}

export interface TeamCalendar {
  from: string;
  to: string;
  outlookAutoSync: boolean;
  items: TeamCalendarItem[];
}

interface CalendarDay {
  key: string;
  date: Date;
  inMonth: boolean;
  today: boolean;
  items: TeamCalendarItem[];
}

const pad = (value: number) => String(value).padStart(2, '0');
export const dayKey = (date: Date) =>
  `${date.getFullYear()}-${pad(date.getMonth() + 1)}-${pad(date.getDate())}`;

export function outlookLabel(status: string | null): string {
  if (status === 'synced') return 'In Outlook';
  if (status === 'pending' || status === 'processing') return 'Adding to Outlook';
  if (status === 'failed') return 'Outlook sync failed';
  return '';
}

@Component({
  selector: 'app-team-calendar-page',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [DatePipe, RouterLink, Button, Feedback, PageHeader],
  templateUrl: './team-calendar-page.html',
  styleUrl: './team-calendar-page.scss',
})
export class TeamCalendarPage {
  private readonly api = inject(ReviewApi);
  private readonly destroy = inject(DestroyRef);
  private request?: Subscription;
  readonly space = inject(WorkspaceSession);
  readonly weekdays = ['Mon', 'Tue', 'Wed', 'Thu', 'Fri', 'Sat', 'Sun'];
  readonly month = signal(new Date(new Date().getFullYear(), new Date().getMonth(), 1));
  readonly items = signal<TeamCalendarItem[]>([]);
  readonly autoSync = signal<boolean | null>(null);
  readonly busy = signal(false);
  readonly error = signal('');
  readonly outlookLabel = outlookLabel;

  readonly days = computed<CalendarDay[]>(() => {
    const first = this.firstDay(this.month());
    const today = dayKey(new Date());
    const byDay = new Map<string, TeamCalendarItem[]>();
    for (const item of this.items()) {
      const key = item.startsAt ? dayKey(new Date(item.startsAt)) : item.dueDate;
      if (!key) continue;
      byDay.set(key, [...(byDay.get(key) ?? []), item]);
    }
    return Array.from({ length: 42 }, (_, index) => {
      const date = new Date(first.getFullYear(), first.getMonth(), first.getDate() + index);
      const key = dayKey(date);
      return {
        key,
        date,
        inMonth: date.getMonth() === this.month().getMonth(),
        today: key === today,
        items: (byDay.get(key) ?? []).sort((a, b) =>
          (a.startsAt ?? '').localeCompare(b.startsAt ?? ''),
        ),
      };
    });
  });

  readonly agenda = computed(() =>
    this.days().filter((day) => day.inMonth && day.items.length > 0),
  );

  constructor() {
    inject(ActivatedRoute)
      .parent?.paramMap.pipe(takeUntilDestroyed())
      .subscribe(() => this.load());
  }

  move(months: number) {
    const current = this.month();
    this.month.set(
      months === 0
        ? new Date(new Date().getFullYear(), new Date().getMonth(), 1)
        : new Date(current.getFullYear(), current.getMonth() + months, 1),
    );
    this.load();
  }

  load() {
    this.request?.unsubscribe();
    const path = this.space.path();
    if (!path || path === '/') return;
    const first = this.firstDay(this.month());
    const last = new Date(first.getFullYear(), first.getMonth(), first.getDate() + 41);
    this.busy.set(true);
    this.error.set('');
    this.request = this.api
      .get<TeamCalendar>(`${path}/team-calendar`, { from: dayKey(first), to: dayKey(last) })
      .pipe(takeUntilDestroyed(this.destroy))
      .subscribe({
        next: (calendar) => {
          this.items.set(calendar.items);
          this.autoSync.set(calendar.outlookAutoSync);
          this.busy.set(false);
        },
        error: (error) => {
          this.items.set([]);
          this.error.set(reviewError(error));
          this.busy.set(false);
        },
      });
  }

  itemRoute(item: TeamCalendarItem) {
    return item.kind === 'task'
      ? [this.space.route(), 'meetings', item.meetingId, 'outcomes', item.id]
      : [this.space.route(), 'meetings', item.meetingId];
  }

  private firstDay(month: Date) {
    const offset = (month.getDay() + 6) % 7;
    return new Date(month.getFullYear(), month.getMonth(), 1 - offset);
  }
}
