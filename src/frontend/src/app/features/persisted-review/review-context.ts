import { DestroyRef, Injectable, computed, effect, inject, signal } from '@angular/core';
import { HttpErrorResponse } from '@angular/common/http';
import { ReplaySubject, Subject, Subscription, forkJoin, takeUntil, finalize } from 'rxjs';
import { AuthService } from '../../core/auth/auth';
import { ReviewApi, part, reviewError } from './review-api';
import { ReviewAccess } from './review-models';
import { MeetingRecord, RevisionRecord, WorkspaceRecord } from '../intake/intake-api';

export interface ReviewScope {
  workspaceId: string;
  meetingId: string;
  path: string;
  base: string;
}
export interface ReviewMeeting extends MeetingRecord {
  heldAt: string | null;
  timeZone: string;
}
@Injectable()
export class ReviewContext {
  readonly api = inject(ReviewApi);
  readonly auth = inject(AuthService);
  readonly changes = new ReplaySubject<ReviewScope | null>(1);
  readonly reset = new Subject<void>();
  readonly scope = signal<ReviewScope | null>(null);
  readonly access = signal<ReviewAccess | null>(null);
  readonly meeting = signal<ReviewMeeting | null>(null);
  readonly workspace = signal<WorkspaceRecord | null>(null);
  readonly sources = signal<RevisionRecord[]>([]);
  readonly loading = signal(false);
  readonly refreshing = signal(false);
  private destroyed = false;
  readonly error = signal('');
  readonly canWrite = computed(
    () => !!this.access()?.canWrite && !this.meeting()?.archivedAt && !this.refreshing(),
  );
  readonly canReview = computed(
    () => !!this.access()?.canReview && !this.meeting()?.archivedAt && !this.refreshing(),
  );
  readonly currentSource = computed(() => this.sources()[0]?.id ?? null);
  private target: [string, string] | null = null;
  private loadingRequest?: Subscription;
  constructor() {
    const destroy = inject(DestroyRef);
    this.changes.next(null);
    effect(() => {
      const status = this.auth.session().status;
      if (this.auth.signingOut() || status === 'anonymous' || status === 'unavailable')
        this.clear('Sign in or refresh your session to view workspace records.');
    });
    destroy.onDestroy(() => {
      this.destroyed = true;
      this.clear('');
      this.reset.complete();
      this.changes.complete();
    });
  }
  open(workspace: string, meeting: string) {
    if (this.destroyed) return;
    this.target = [workspace, meeting];
    this.clear('');
    this.loading.set(true);
    const scope = {
      workspaceId: workspace,
      meetingId: meeting,
      path: `/${part(workspace)}/meetings/${part(meeting)}`,
      base: `/app/workspaces/${workspace}/meetings/${meeting}`,
    };
    this.loadingRequest = this.resources(scope).subscribe({
      next: (data) => {
        this.apply(data);
        this.scope.set(scope);
        this.loading.set(false);
        this.changes.next(scope);
      },
      error: (e) => {
        this.loading.set(false);
        this.error.set(reviewError(e));
      },
    });
  }
  retry() {
    if (this.target) this.open(...this.target);
  }
  refreshAccess() {
    const scope = this.scope();
    if (!scope || this.destroyed) return;
    this.loadingRequest?.unsubscribe();
    this.refreshing.set(true);
    this.loadingRequest = this.resources(scope)
      .pipe(
        takeUntil(this.reset),
        finalize(() => this.refreshing.set(false)),
      )
      .subscribe({
        next: (data) => this.apply(data),
        error: (e) => {
          this.clear(reviewError(e));
          if (e instanceof HttpErrorResponse && e.status === 401) void this.auth.refreshSession();
        },
      });
  }
  fail(e: unknown): string {
    const text = reviewError(e);
    if (e instanceof HttpErrorResponse && [401, 403, 404].includes(e.status)) {
      this.clear(text);
      if (e.status === 401) void this.auth.refreshSession();
    }
    return text;
  }
  private resources(s: ReviewScope) {
    return forkJoin({
      access: this.api.get<ReviewAccess>(`/${part(s.workspaceId)}/review-access`),
      workspace: this.api.get<WorkspaceRecord>(`/${part(s.workspaceId)}`),
      meeting: this.api.get<ReviewMeeting>(s.path),
      sources: this.api.get<RevisionRecord[]>(`${s.path}/transcript-revisions`),
    });
  }
  private apply(data: {
    access: ReviewAccess;
    workspace: WorkspaceRecord;
    meeting: ReviewMeeting;
    sources: RevisionRecord[];
  }) {
    this.access.set(data.access);
    this.workspace.set(data.workspace);
    this.meeting.set(data.meeting);
    this.sources.set(data.sources);
    this.error.set('');
  }
  private clear(message: string) {
    this.loadingRequest?.unsubscribe();
    this.reset.next();
    this.scope.set(null);
    this.access.set(null);
    this.workspace.set(null);
    this.meeting.set(null);
    this.sources.set([]);
    this.loading.set(false);
    this.error.set(message);
    this.changes.next(null);
  }
}
