import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  effect,
  inject,
  signal,
} from '@angular/core';
import { DatePipe } from '@angular/common';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { combineLatest, Subscription, switchMap, timer } from 'rxjs';
import { Button } from '../../../shared/ui/button';
import { EmptyState } from '../../../shared/ui/empty-state/empty-state';
import { Feedback } from '../../../shared/ui/feedback/feedback';
import { Icon } from '../../../shared/icon/icon';
import { ListToolbar } from '../../../shared/ui/list-toolbar/list-toolbar';
import { RecordSearch } from '../../../shared/ui/record-search/record-search';
import { Tabs } from '../../../shared/ui/tabs/tabs';
import { PageHeader } from '../../../shared/ui/page-header/page-header';
import { StatusTag } from '../../../shared/ui/status-tag/status-tag';
import { WorkspaceSession } from '../../../core/state/workspace-session';
import { AuthService } from '../../../core/auth/auth';
import { ReviewApi, part, reviewError } from '../review-api';
import { DecisionLedgerItem, Page, uniqueRecords } from '../review-models';

@Component({
  selector: 'app-decision-ledger-page',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    DatePipe,
    RouterLink,
    Button,
    EmptyState,
    Feedback,
    Icon,
    ListToolbar,
    PageHeader,
    RecordSearch,
    StatusTag,
    Tabs,
  ],
  templateUrl: './decision-ledger-page.html',
  styles: `
    .meeting-scope {
      margin-block: 0 16px;
      display: flex;
      flex-wrap: wrap;
      gap: 8px 14px;
      align-items: center;
    }
    .relations {
      display: flex;
      align-items: center;
      flex-wrap: wrap;
      gap: 4px 12px;
      padding: 0 20px 10px 73px;
    }
    .relations a {
      gap: 6px;
      padding-inline: 6px;
      min-height: 36px;
      text-decoration: underline;
      text-underline-offset: 3px;
    }
    @media (max-width: 640px) {
      .relations {
        padding-inline: 14px;
      }
    }
  `,
})
export class DecisionLedgerPage {
  private readonly api = inject(ReviewApi);
  private readonly auth = inject(AuthService);
  private readonly route = inject(ActivatedRoute);
  private readonly destroy = inject(DestroyRef);
  private request?: Subscription;
  readonly space = inject(WorkspaceSession);
  readonly workspace = this.space.id;
  readonly meeting = signal<string | null>(null);
  readonly status = signal('effective');
  readonly query = signal('');
  readonly filters = [
    { value: 'effective', label: 'In effect' },
    { value: 'superseded', label: 'Replaced' },
    { value: 'all', label: 'All' },
  ];
  readonly rows = signal<DecisionLedgerItem[]>([]);
  readonly cursor = signal<string | null>(null);
  readonly busy = signal(false);
  readonly error = signal('');

  constructor() {
    combineLatest([this.route.parent!.paramMap, this.route.queryParamMap])
      .pipe(takeUntilDestroyed())
      .subscribe(([params, query]) => {
        if (params.get('workspaceId') !== this.workspace()) return;
        this.meeting.set(query.get('meetingId'));
        this.load();
      });
    effect(() => {
      const status = this.auth.session().status;
      if (this.auth.signingOut() || status === 'anonymous' || status === 'unavailable') {
        this.request?.unsubscribe();
        this.rows.set([]);
        this.cursor.set(null);
        this.busy.set(false);
        this.error.set('Sign in or refresh your session to view workspace decisions.');
      }
    });
  }

  filter(status: string) {
    if (status === this.status()) return;
    this.status.set(status);
    this.load();
  }

  search(query: string) {
    this.query.set(query);
    this.load(null, query.trim() ? 200 : 0);
  }

  load(cursor: string | null = null, delay = 0) {
    this.request?.unsubscribe();
    if (!cursor) {
      this.rows.set([]);
      this.cursor.set(null);
    }
    if (
      !this.workspace() ||
      this.auth.signingOut() ||
      this.auth.session().status !== 'authenticated'
    )
      return;
    this.busy.set(true);
    this.error.set('');
    const path = `/${part(this.workspace())}/decisions`;
    const params = {
      status: this.status(),
      meetingId: this.meeting(),
      search: this.query().trim(),
      cursor,
    };
    this.request = timer(delay)
      .pipe(
        switchMap(() => this.api.get<Page<DecisionLedgerItem>>(path, params)),
        takeUntilDestroyed(this.destroy),
      )
      .subscribe({
        next: (page) => {
          this.rows.update((rows) => uniqueRecords([...rows, ...page.items]));
          this.cursor.set(page.nextCursor);
          this.busy.set(false);
        },
        error: (error) => {
          if ([401, 403, 404].includes(error?.status)) {
            this.rows.set([]);
            this.cursor.set(null);
          }
          if (error?.status === 401) void this.auth.refreshSession();
          this.error.set(reviewError(error));
          this.busy.set(false);
        },
      });
  }

  outcomeRoute(meetingId: string, outcomeId: string) {
    return ['/app/workspaces', this.workspace(), 'meetings', meetingId, 'outcomes', outcomeId];
  }
}
