import { Button } from '../../../shared/ui/button';
import { DatePipe, NgTemplateOutlet } from '@angular/common';
import { Icon } from '../../../shared/icon/icon';
import { EmptyState } from '../../../shared/ui/empty-state/empty-state';
import { PageHeader } from '../../../shared/ui/page-header/page-header';
import { StatusTag } from '../../../shared/ui/status-tag/status-tag';
import { Loading } from '../../../shared/ui/loading/loading';
import { ProgressStep, ProgressSteps } from '../../../shared/ui/progress-steps/progress-steps';
import { Component, DestroyRef, computed, inject, signal, effect, untracked } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { HttpErrorResponse } from '@angular/common/http';
import {
  Observable,
  EMPTY,
  Subject,
  Subscription,
  catchError,
  combineLatest,
  fromEvent,
  merge,
  of,
  switchMap,
  takeUntil,
} from 'rxjs';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { ReviewContext, ReviewScope } from '../review-context';
import { PendingAnalysis, part, pollRun } from '../review-api';
import {
  Activity,
  DraftContent,
  Filters,
  Kind,
  Outcome,
  Page,
  ReviewResult,
  Run,
  RunRequest,
  activityLabel,
  emptyDraft,
  uniqueRecords,
  validDraft,
} from '../review-models';
import { DraftEditor } from '../draft-editor/draft-editor';
import { OutlookExport } from '../../microsoft/outlook-export';
import { MemberPicker } from '../member-picker/member-picker';
@Component({
  selector: 'app-meeting-review-page',
  imports: [
    Button,
    DatePipe,
    FormsModule,
    RouterLink,
    DraftEditor,
    MemberPicker,
    Icon,
    EmptyState,
    PageHeader,
    StatusTag,
    Loading,
    ProgressSteps,
    NgTemplateOutlet,
    OutlookExport,
  ],
  templateUrl: './meeting-review-page.html',
  styleUrls: ['../review-ui.scss', './meeting-review-page.scss'],
})
export class MeetingReviewPage {
  readonly activityLabel = activityLabel;
  readonly context = inject(ReviewContext);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly destroy = inject(DestroyRef);
  private readonly viewReset = new Subject<void>();
  private readonly refreshRun = new Subject<void>();
  private readonly requests = new PendingAnalysis();
  readonly run = signal<Run | null>(null);
  readonly runs = signal<Run[]>([]);
  readonly runCursor = signal<string | null>(null);
  readonly outcomes = signal<Outcome[]>([]);
  readonly outcomeCursor = signal<string | null>(null);
  readonly manualOutcomes = signal<Outcome[]>([]);
  readonly manualCursor = signal<string | null>(null);
  readonly events = signal<Activity[]>([]);
  readonly eventCursor = signal<string | null>(null);
  protected readonly listPreviewSize = 3;
  protected readonly resultsExpanded = signal(false);
  protected readonly historyExpanded = signal(false);
  readonly error = signal('');
  readonly writing = signal(false);
  readonly loading = signal(false);
  readonly outputsLoading = signal(false);
  readonly pending = signal<RunRequest | null>(null);
  /** Workflow position shown under the title; review/hand-off are guidance, not authorization. */
  readonly progress = computed<ProgressStep[]>(() => {
    const hasSource = this.context.sources().length > 0;
    const analysed = this.run()?.status === 'Succeeded';
    return [
      { label: 'Transcript', state: hasSource ? 'done' : 'current' },
      { label: 'Analysis', state: analysed ? 'done' : hasSource ? 'current' : 'upcoming' },
      { label: 'Review drafts', state: analysed ? 'current' : 'upcoming' },
      { label: 'Confirm and hand off', state: 'upcoming' },
    ];
  });
  readonly transcriptPercent = computed(() => {
    const progress = this.run()?.progress;
    if (
      !progress ||
      !Number.isSafeInteger(progress.totalChunks) ||
      !Number.isSafeInteger(progress.completedChunks) ||
      progress.totalChunks <= 0 ||
      progress.completedChunks < 0 ||
      progress.completedChunks > progress.totalChunks
    ) {
      return null;
    }
    return Math.floor((progress.completedChunks / progress.totalChunks) * 100);
  });
  readonly manualDraft = signal<DraftContent>(emptyDraft());
  readonly manualSource = signal<string | null>(null);
  readonly manualKind = signal<Kind>('Task');
  readonly manualConflict = signal(false);
  readonly allSources = signal(false);
  reason = '';
  filters: Filters = {
    kind: '',
    reviewStatus: '',
    ownerMemberId: '',
    ownerState: 'Any',
    dueState: 'Any',
    dueFrom: '',
    dueTo: '',
  };
  readonly valid = validDraft;
  constructor() {
    combineLatest([this.context.changes, this.route.paramMap])
      .pipe(
        switchMap(([scope, params]) => {
          this.reset();
          if (!scope) return EMPTY;
          this.manualSource.set(this.context.currentSource());
          this.loadHistory(true);
          const runId = params.get('runId');
          this.loading.set(true);
          return this.context.api
            .get<Page<Run>>(`${scope.path}/analysis-runs`, {
              transcriptRevisionId: this.context.currentSource(),
            })
            .pipe(
              switchMap((page) => {
                this.runs.set(page.items);
                this.runCursor.set(page.nextCursor);
                this.loading.set(false);
                if (!runId)
                  return this.defaultRun(scope, page, page.items[0]?.id ?? null).pipe(
                    switchMap((id) => {
                      if (id)
                        void this.router.navigateByUrl(`${scope.base}/runs/${id}`, {
                          replaceUrl: true,
                        });
                      return EMPTY;
                    }),
                  );
                return merge(
                  of(undefined),
                  this.refreshRun,
                  fromEvent(document, 'visibilitychange'),
                ).pipe(
                  switchMap(() =>
                    document.hidden
                      ? EMPTY
                      : pollRun(() =>
                          this.context.api.get<Run>(`${scope.path}/analysis-runs/${part(runId)}`),
                        ).pipe(
                          catchError((e) => {
                            this.error.set(this.context.fail(e));
                            return EMPTY;
                          }),
                        ),
                  ),
                );
              }),
              catchError((e) => {
                this.loading.set(false);
                this.error.set(this.context.fail(e));
                return EMPTY;
              }),
            );
        }),
        takeUntilDestroyed(),
      )
      .subscribe((run) => {
        const firstSuccess = run.status === 'Succeeded' && this.run()?.status !== 'Succeeded';
        this.run.set(run);
        if (firstSuccess) this.loadOutcomes(true);
      });
    effect(() => {
      const scope = this.context.scope(),
        source = this.context.currentSource();
      if (scope && source) {
        this.manualOutcomes.set([]);
        untracked(() => this.loadManual(true));
      }
    });
    this.destroy.onDestroy(() => {
      this.viewReset.next();
      this.viewReset.complete();
    });
  }
  private guarded<T>(request: Observable<T>) {
    return request.pipe(
      takeUntil(this.viewReset),
      takeUntil(this.context.reset),
      takeUntilDestroyed(this.destroy),
    );
  }
  private reset() {
    this.viewReset.next();
    this.run.set(null);
    this.runs.set([]);
    this.outcomes.set([]);
    this.manualOutcomes.set([]);
    this.events.set([]);
    this.resultsExpanded.set(false);
    this.historyExpanded.set(false);
    this.error.set('');
    this.requests.clear();
    this.pending.set(null);
    this.writing.set(false);
    this.loading.set(false);
    this.outputsLoading.set(false);
    this.manualDraft.set(emptyDraft());
    this.manualKind.set('Task');
    this.manualConflict.set(false);
    this.reason = '';
    this.allSources.set(false);
    this.runCursor.set(null);
    this.outcomeCursor.set(null);
    this.manualCursor.set(null);
    this.eventCursor.set(null);
    this.outputRequest++;
  }
  private defaultRun(
    scope: ReviewScope,
    page: Page<Run>,
    fallback: string | null,
  ): Observable<string | null> {
    const success = page.items.find((r) => r.status === 'Succeeded');
    if (success) return of(success.id);
    if (!page.nextCursor) return of(fallback);
    return this.context.api
      .get<Page<Run>>(`${scope.path}/analysis-runs`, {
        transcriptRevisionId: this.context.currentSource(),
        cursor: page.nextCursor,
      })
      .pipe(
        switchMap((next) => {
          this.runs.update((r) => [...r, ...next.items]);
          this.runCursor.set(next.nextCursor);
          return this.defaultRun(scope, next, fallback);
        }),
      );
  }
  requestAnalysis(retry = false) {
    const scope = this.context.scope();
    const source = this.context.currentSource();
    const meeting = this.context.meeting();
    if (!scope || !source || !meeting || !this.context.canWrite() || this.writing()) return;
    if (!retry) this.requests.clear();
    const request = this.requests.begin(source, meeting.version);
    this.pending.set(request);
    this.writing.set(true);
    this.error.set('');
    this.guarded(this.context.api.post<Run>(`${scope.path}/analysis-runs`, request)).subscribe({
      next: (run) => {
        this.writing.set(false);
        this.requests.clear();
        this.pending.set(null);
        void this.router.navigateByUrl(`${scope.base}/runs/${run.id}`);
      },
      error: (e) => {
        this.writing.set(false);
        this.error.set(this.context.fail(e));
      },
    });
  }
  discardRequest() {
    this.requests.clear();
    this.pending.set(null);
  }
  refresh() {
    this.refreshRun.next();
    this.context.refreshAccess();
    this.loadManual(true);
    this.loadHistory(true);
  }
  moreRuns(all = false) {
    const s = this.context.scope();
    if (!s) return;
    if (all) this.allSources.set(true);
    this.guarded(
      this.context.api.get<Page<Run>>(`${s.path}/analysis-runs`, {
        ...(this.allSources() ? {} : { transcriptRevisionId: this.context.currentSource() }),
        ...(all ? {} : { cursor: this.runCursor() }),
      }),
    ).subscribe({
      next: (p) => {
        this.runs.set(all ? p.items : uniqueRecords([...this.runs(), ...p.items]));
        this.runCursor.set(p.nextCursor);
      },
      error: (e) => this.error.set(this.context.fail(e)),
    });
  }
  ownerStateChanged(state: string) {
    this.filters.ownerState = state;
    if (state === 'Missing') this.filters.ownerMemberId = '';
  }
  dueStateChanged(state: string) {
    this.filters.dueState = state;
    if (state === 'Missing') {
      this.filters.dueFrom = '';
      this.filters.dueTo = '';
    }
  }
  private outputRequest = 0;
  private outputSubscription?: Subscription;
  loadOutcomes(reset = true) {
    const scope = this.context.scope();
    const run = this.run();
    if (!scope || !run || run.status !== 'Succeeded') return;
    const request = ++this.outputRequest;
    this.outputSubscription?.unsubscribe();
    if (reset) {
      this.outcomes.set([]);
      this.outcomeCursor.set(null);
    }
    this.outputsLoading.set(true);
    this.outputSubscription = this.guarded(
      this.context.api.get<Page<Outcome>>(`${scope.path}/outcomes`, {
        analysisRunId: run.id,
        ...this.filters,
        ...(reset ? {} : { cursor: this.outcomeCursor() }),
      }),
    ).subscribe({
      next: (p) => {
        if (request !== this.outputRequest) return;
        this.outcomes.set(reset ? p.items : uniqueRecords([...this.outcomes(), ...p.items]));
        this.outcomeCursor.set(p.nextCursor);
        this.outputsLoading.set(false);
      },
      error: (e) => {
        if (request !== this.outputRequest) return;
        this.outputsLoading.set(false);
        this.error.set(this.context.fail(e));
      },
    });
  }
  loadManual(reset = true) {
    const s = this.context.scope(),
      source = this.context.currentSource();
    if (!s || !source) return;
    this.guarded(
      this.context.api.get<Page<Outcome>>(`${s.path}/outcomes`, {
        origin: 'Manual',
        transcriptRevisionId: source,
        ...(reset ? {} : { cursor: this.manualCursor() }),
      }),
    ).subscribe({
      next: (p) => {
        if (source !== this.context.currentSource()) return;
        this.manualOutcomes.set(
          reset ? p.items : uniqueRecords([...this.manualOutcomes(), ...p.items]),
        );
        this.manualCursor.set(p.nextCursor);
      },
      error: (e) => this.error.set(this.context.fail(e)),
    });
  }
  loadHistory(reset = true) {
    const s = this.context.scope();
    if (!s) return;
    this.guarded(
      this.context.api.get<Page<Activity>>(
        `${s.path}/activity`,
        reset ? {} : { cursor: this.eventCursor() },
      ),
    ).subscribe({
      next: (p) => {
        this.events.set(reset ? p.items : uniqueRecords([...this.events(), ...p.items]));
        this.eventCursor.set(p.nextCursor);
      },
      error: (e) => this.error.set(this.context.fail(e)),
    });
  }
  newManual() {
    this.manualSource.set(this.context.currentSource());
    this.manualDraft.set(emptyDraft());
    this.manualConflict.set(false);
    this.reason = '';
  }
  kindChanged(kind: Kind) {
    this.manualKind.set(kind);
    if (kind !== 'Task')
      this.manualDraft.update((d) => ({
        ...d,
        ownerMemberId: null,
        dueDate: null,
        proposedOwnerText: null,
        proposedDueText: null,
        evidence: d.evidence.filter((e) => e.purpose === 'Content'),
      }));
  }
  createManual() {
    const s = this.context.scope(),
      source = this.manualSource();
    if (
      !s ||
      !source ||
      this.writing() ||
      !this.context.canWrite() ||
      source !== this.context.currentSource() ||
      this.manualConflict()
    )
      return;
    this.writing.set(true);
    this.error.set('');
    this.guarded(
      this.context.api.post<ReviewResult>(`${s.path}/outcomes`, {
        transcriptRevisionId: source,
        expectedMeetingVersion: this.context.meeting()!.version,
        kind: this.manualKind(),
        content: this.manualDraft(),
        reason: this.reason,
      }),
    ).subscribe({
      next: (r) => {
        this.writing.set(false);
        void this.router.navigateByUrl(`${s.base}/outcomes/${r.id}`);
      },
      error: (e) => {
        this.writing.set(false);
        if (
          !(e instanceof HttpErrorResponse) ||
          e.status === 0 ||
          e.status === 409 ||
          e.status >= 500
        )
          this.manualConflict.set(true);
        this.error.set(this.context.fail(e));
      },
    });
  }
  reviewManualConflict() {
    this.context.refreshAccess();
    this.loadManual(true);
    this.loadHistory(true);
  }
  allowSeparateProposal() {
    if (this.context.canWrite()) this.manualConflict.set(false);
  }
}
