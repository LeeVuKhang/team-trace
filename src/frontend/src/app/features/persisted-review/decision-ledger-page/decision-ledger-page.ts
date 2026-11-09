import { Component, DestroyRef, effect, inject, signal } from '@angular/core';
import { DatePipe } from '@angular/common';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { combineLatest, Subscription } from 'rxjs';
import { AuthService } from '../../../core/auth/auth';
import { ReviewApi, part, reviewError } from '../review-api';
import { DecisionLedgerItem, Page, uniqueRecords } from '../review-models';

@Component({
  selector: 'app-decision-ledger-page',
  imports: [DatePipe, RouterLink],
  templateUrl: './decision-ledger-page.html',
  styleUrls: ['../review-ui.scss', '../review-shell/review-shell.scss'],
})
export class DecisionLedgerPage {
  private readonly api = inject(ReviewApi);
  private readonly auth = inject(AuthService);
  private readonly route = inject(ActivatedRoute);
  private readonly destroy = inject(DestroyRef);
  private request?: Subscription;
  readonly workspace = signal('');
  readonly meeting = signal<string | null>(null);
  readonly status = signal('effective');
  readonly rows = signal<DecisionLedgerItem[]>([]);
  readonly cursor = signal<string | null>(null);
  readonly busy = signal(false);
  readonly error = signal('');

  constructor() {
    combineLatest([this.route.paramMap, this.route.queryParamMap])
      .pipe(takeUntilDestroyed())
      .subscribe(([params, query]) => {
        this.workspace.set(params.get('workspaceId') ?? '');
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
    this.status.set(status);
    this.load();
  }

  load(cursor: string | null = null) {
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
    this.request = this.api
      .get<Page<DecisionLedgerItem>>(`/${part(this.workspace())}/decisions`, {
        status: this.status(),
        meetingId: this.meeting(),
        cursor,
      })
      .pipe(takeUntilDestroyed(this.destroy))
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
