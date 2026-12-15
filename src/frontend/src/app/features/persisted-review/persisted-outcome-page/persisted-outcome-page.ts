import { Button } from '../../../shared/ui/button';
import { Icon } from '../../../shared/icon/icon';
import { PageHeader } from '../../../shared/ui/page-header/page-header';
import { Dialog } from '../../../shared/ui/dialog/dialog';
import { StatusTag } from '../../../shared/ui/status-tag/status-tag';
import { formatTimestamp } from '../../../shared/format-timestamp';
import { DatePipe, NgTemplateOutlet } from '@angular/common';
import {
  Component,
  DestroyRef,
  ElementRef,
  computed,
  effect,
  inject,
  linkedSignal,
  signal,
  viewChild,
} from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { HttpErrorResponse } from '@angular/common/http';
import {
  EMPTY,
  Observable,
  Subject,
  Subscription,
  catchError,
  combineLatest,
  forkJoin,
  of,
  switchMap,
  takeUntil,
} from 'rxjs';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { ReviewContext } from '../review-context';
import { part } from '../review-api';
import {
  Activity,
  DecisionLedgerItem,
  DraftContent,
  Outcome,
  Page,
  ReviewResult,
  Segment,
  Snapshot,
  activityLabel,
  editSnapshot,
  emptyDraft,
  evidencePurposeLabel,
  groupEvidence,
  uniqueRecords,
  validDraft,
} from '../review-models';
import { DraftEditor } from '../draft-editor/draft-editor';
import { HandoffPanel } from '../handoff-panel/handoff-panel';
@Component({
  selector: 'app-persisted-outcome-page',
  imports: [
    Button,
    DatePipe,
    Dialog,
    FormsModule,
    NgTemplateOutlet,
    RouterLink,
    DraftEditor,
    HandoffPanel,
    Icon,
    PageHeader,
    StatusTag,
  ],
  templateUrl: './persisted-outcome-page.html',
  styleUrls: ['../review-ui.scss', './persisted-outcome-page.scss'],
})
export class PersistedOutcomePage {
  readonly activityLabel = activityLabel;
  readonly timestamp = formatTimestamp;
  readonly purposeLabel = evidencePurposeLabel;
  readonly context = inject(ReviewContext);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly destroy = inject(DestroyRef);
  private readonly reset = new Subject<void>();
  private evidenceRequest?: Subscription;
  private targetRequest?: Subscription;
  readonly outcome = signal<Outcome | null>(null);
  readonly snapshot = signal<Snapshot | null>(null);
  protected readonly evidencePreviewCount = 3;
  protected readonly evidencePreviewLength = 160;
  protected readonly evidenceExpanded = linkedSignal({
    source: () => this.snapshot()?.id,
    computation: () => false,
  });
  protected readonly evidenceGroups = computed(() =>
    groupEvidence(this.snapshot()?.evidence ?? []),
  );
  protected readonly hasMoreEvidence = computed(() => {
    const items = this.evidenceGroups();
    return (
      items.length > this.evidencePreviewCount ||
      items.some((item) => item.content.length > this.evidencePreviewLength)
    );
  });
  readonly historical = signal(false);
  readonly draft = signal<DraftContent>(emptyDraft());
  readonly dirty = signal(false);
  readonly editing = signal(false);
  readonly loading = signal(false);
  readonly busy = signal(false);
  readonly error = signal('');
  readonly notice = signal('');
  readonly editError = signal('');
  readonly editNotice = signal('');
  readonly conflict = signal(false);
  readonly comparison = signal<Outcome | null>(null);
  readonly needsReload = signal(false);
  readonly preview = signal(false);
  readonly targets = signal<DecisionLedgerItem[]>([]);
  readonly targetCursor = signal<string | null>(null);
  readonly targetsLoading = signal(false);
  readonly targetError = signal('');
  readonly targetId = signal('');
  readonly target = computed(() => this.targets().find((row) => row.id === this.targetId()));
  readonly evidence = signal<Segment | null>(null);
  readonly evidenceLoading = signal(false);
  readonly revisions = signal<Snapshot[]>([]);
  readonly revisionCursor = signal<string | null>(null);
  readonly events = signal<Activity[]>([]);
  readonly eventCursor = signal<string | null>(null);
  readonly evidenceElement = viewChild<ElementRef<HTMLElement>>('evidenceTitle');
  private readonly editFeedback = viewChild<ElementRef<HTMLElement>>('editFeedback');
  readonly canEdit = computed(
    () =>
      !this.loading() &&
      !this.historical() &&
      !this.conflict() &&
      !this.needsReload() &&
      this.context.canWrite() &&
      !!this.outcome()?.permittedActions.correct,
  );
  readonly canDiscardEdit = computed(
    () => !this.busy() && !this.loading() && !this.conflict() && !this.needsReload(),
  );
  readonly canConfirm = computed(
    () =>
      !this.loading() &&
      !this.historical() &&
      !this.conflict() &&
      !this.needsReload() &&
      !this.dirty() &&
      this.context.canReview() &&
      !!this.outcome()?.permittedActions.confirm &&
      this.outcome()?.transcriptRevisionId === this.context.currentSource(),
  );
  readonly canReject = computed(
    () =>
      !this.loading() &&
      !this.historical() &&
      !this.conflict() &&
      !this.needsReload() &&
      !this.dirty() &&
      this.context.canReview() &&
      !!this.outcome()?.permittedActions.reject,
  );
  readonly contentEvidenceCount = computed(
    () =>
      this.outcome()?.latestRevision.evidence.filter((e) => e.purpose === 'Content').length ?? 0,
  );
  readonly reviewed = computed(() =>
    this.events().find(
      (e) =>
        e.outcomeRevisionId === this.snapshot()?.id &&
        (e.action === 'OutcomeConfirmed' || e.action === 'OutcomeRejected'),
    ),
  );
  reason = '';
  rejectionReason = '';
  readonly valid = validDraft;
  constructor() {
    combineLatest([this.context.changes, this.route.paramMap, this.route.queryParamMap])
      .pipe(
        switchMap(([scope, params, query]) => {
          this.clear();
          if (!scope) return EMPTY;
          this.loading.set(true);
          const id = params.get('outcomeId')!,
            revision = query.get('revision');
          this.historical.set(!!revision);
          return forkJoin({
            outcome: this.context.api.get<Outcome>(`${scope.path}/outcomes/${part(id)}`),
            snapshot: revision
              ? this.context.api.get<Snapshot>(
                  `${scope.path}/outcomes/${part(id)}/revisions/${part(revision)}`,
                )
              : of(null),
          }).pipe(
            catchError((e) => {
              this.loading.set(false);
              this.error.set(this.context.fail(e));
              return EMPTY;
            }),
          );
        }),
        takeUntilDestroyed(),
      )
      .subscribe((data) => {
        this.outcome.set(data.outcome);
        this.snapshot.set(data.snapshot ?? data.outcome.latestRevision);
        this.draft.set(editSnapshot(data.outcome.latestRevision));
        this.loading.set(false);
        this.loadRevisions(true);
        this.loadHistory(true);
      });
    effect(() => {
      const el = this.evidenceElement();
      if (el) queueMicrotask(() => el.nativeElement.focus());
    });
    effect(() => {
      const feedback = this.editFeedback();
      if (feedback && (this.editError() || this.editNotice()))
        queueMicrotask(() => feedback.nativeElement.focus());
    });
    this.destroy.onDestroy(() => {
      this.reset.next();
      this.reset.complete();
      this.evidenceRequest?.unsubscribe();
    });
  }
  private guarded<T>(request: Observable<T>) {
    return request.pipe(
      takeUntil(this.reset),
      takeUntil(this.context.reset),
      takeUntilDestroyed(this.destroy),
    );
  }
  private clear() {
    this.reset.next();
    this.outcome.set(null);
    this.snapshot.set(null);
    this.draft.set(emptyDraft());
    this.dirty.set(false);
    this.editing.set(false);
    this.loading.set(false);
    this.busy.set(false);
    this.error.set('');
    this.notice.set('');
    this.editError.set('');
    this.editNotice.set('');
    this.conflict.set(false);
    this.comparison.set(null);
    this.preview.set(false);
    this.clearTargets();
    this.needsReload.set(false);
    this.evidence.set(null);
    this.evidenceLoading.set(false);
    this.revisions.set([]);
    this.revisionCursor.set(null);
    this.events.set([]);
    this.eventCursor.set(null);
    this.reason = '';
    this.rejectionReason = '';
  }
  edit() {
    if (!this.canEdit() || this.busy() || this.editing()) return;
    this.editing.set(true);
    this.preview.set(false);
    this.clearTargets();
  }
  changed(draft: DraftContent) {
    this.draft.set(draft);
    this.dirty.set(true);
  }
  discard() {
    const o = this.outcome();
    if (o && this.editing() && this.canDiscardEdit()) {
      this.draft.set(editSnapshot(o.latestRevision));
      this.dirty.set(false);
      this.editing.set(false);
      this.editError.set('');
      this.editNotice.set('');
      this.reason = '';
    }
  }
  save() {
    const o = this.outcome(),
      s = this.context.scope();
    if (
      !o ||
      !s ||
      !this.editing() ||
      this.busy() ||
      !this.canEdit() ||
      !this.valid(this.draft()) ||
      !this.reason.trim()
    )
      return;
    this.mutate(
      `${s.path}/outcomes/${part(o.id)}/revisions`,
      {
        expectedVersion: o.version,
        expectedRevisionId: o.latestRevision.id,
        content: this.draft(),
        reason: this.reason,
      },
      this.editError,
    );
  }
  openPreview() {
    if (!this.canConfirm() || this.editing() || this.preview()) return;
    this.clearTargets();
    this.preview.set(true);
    if (this.outcome()?.kind === 'Decision') this.loadTargets();
  }
  cancelPreview() {
    if (this.busy()) return;
    this.preview.set(false);
    this.clearTargets();
  }
  private clearTargets() {
    this.targetRequest?.unsubscribe();
    this.targets.set([]);
    this.targetCursor.set(null);
    this.targetsLoading.set(false);
    this.targetError.set('');
    this.targetId.set('');
  }
  loadTargets() {
    const scope = this.context.scope();
    if (!scope || !this.preview() || this.outcome()?.kind !== 'Decision' || this.targetsLoading())
      return;
    this.targetsLoading.set(true);
    this.targetError.set('');
    this.targetRequest = this.guarded(
      this.context.api.get<Page<DecisionLedgerItem>>(`/${part(scope.workspaceId)}/decisions`, {
        status: 'effective',
        cursor: this.targetCursor(),
      }),
    ).subscribe({
      next: (page) => {
        this.targets.update((rows) => uniqueRecords([...rows, ...page.items]));
        this.targetCursor.set(page.nextCursor);
        this.targetsLoading.set(false);
      },
      error: (error) => {
        this.targetsLoading.set(false);
        this.targetError.set(this.context.fail(error));
      },
    });
  }
  confirm() {
    const o = this.outcome(),
      s = this.context.scope();
    if (!o || !s || this.busy() || !this.canConfirm()) return;
    const target = this.target();
    if (this.targetId() && !target) return;
    this.mutate(`${s.path}/outcomes/${part(o.id)}/confirm`, {
      expectedVersion: o.version,
      expectedRevisionId: o.latestRevision.id,
      expectedTranscriptRevisionId: o.transcriptRevisionId,
      ...(target ? { supersedesOutcomeId: target.id, expectedTargetVersion: target.version } : {}),
    });
  }
  reject() {
    const o = this.outcome(),
      s = this.context.scope();
    if (!o || !s || this.busy() || !this.canReject() || !this.rejectionReason.trim()) return;
    this.mutate(`${s.path}/outcomes/${part(o.id)}/reject`, {
      expectedVersion: o.version,
      expectedRevisionId: o.latestRevision.id,
      reason: this.rejectionReason,
    });
  }
  private mutate(path: string, body: unknown, error = this.error) {
    this.busy.set(true);
    error.set('');
    this.guarded(this.context.api.post<ReviewResult>(path, body)).subscribe({
      next: () => {
        this.busy.set(false);
        this.preview.set(false);
        this.clearTargets();
        if (!this.editing()) this.notice.set('Change saved. Reloading the committed record…');
        this.needsReload.set(true);
        this.reloadCurrent();
      },
      error: (e) => {
        this.busy.set(false);
        this.preview.set(false);
        if (e instanceof HttpErrorResponse && e.status === 409) this.conflict.set(true);
        error.set(this.context.fail(e));
      },
    });
  }
  reloadCurrent() {
    const o = this.outcome(),
      s = this.context.scope();
    if (!o || !s) return;
    this.loading.set(true);
    this.guarded(this.context.api.get<Outcome>(`${s.path}/outcomes/${part(o.id)}`)).subscribe({
      next: (row) => {
        this.outcome.set(row);
        this.snapshot.set(row.latestRevision);
        this.draft.set(editSnapshot(row.latestRevision));
        this.dirty.set(false);
        this.editing.set(false);
        this.needsReload.set(false);
        this.loading.set(false);
        this.conflict.set(false);
        this.error.set('');
        this.editError.set('');
        this.editNotice.set('');
        this.clearTargets();
        this.notice.set('Record refreshed from the server.');
        this.reason = '';
        this.rejectionReason = '';
        this.loadRevisions(true);
        this.loadHistory(true);
      },
      error: (e) => {
        this.loading.set(false);
        (this.editing() ? this.editError : this.error).set(this.context.fail(e));
      },
    });
  }
  compare() {
    const o = this.outcome(),
      s = this.context.scope();
    if (!o || !s || this.busy()) return;
    this.busy.set(true);
    this.guarded(this.context.api.get<Outcome>(`${s.path}/outcomes/${part(o.id)}`)).subscribe({
      next: (row) => {
        this.comparison.set(row);
        this.busy.set(false);
        this.context.refreshAccess();
      },
      error: (e) => {
        this.busy.set(false);
        (this.editing() ? this.editError : this.error).set(this.context.fail(e));
      },
    });
  }
  rebase() {
    const row = this.comparison();
    if (!row || !row.permittedActions.correct || !this.context.canWrite()) return;
    this.outcome.set(row);
    this.snapshot.set(row.latestRevision);
    this.comparison.set(null);
    this.conflict.set(false);
    this.error.set('');
    this.editError.set('');
    this.editing.set(true);
    this.preview.set(false);
    this.dirty.set(true);
    this.editNotice.set(
      `Your text is retained. Review it against revision ${row.latestRevision.revisionNo}, then save deliberately.`,
    );
  }
  showRevision(id: string | null) {
    if (this.dirty() && !window.confirm('Leave these unsaved edits to view a stored revision?'))
      return;
    void this.router.navigate([], {
      relativeTo: this.route,
      queryParams: id ? { revision: id } : {},
    });
  }
  openEvidence(id: string) {
    const snap = this.snapshot(),
      s = this.context.scope();
    if (!snap || !s) return;
    this.evidenceRequest?.unsubscribe();
    this.evidence.set(null);
    this.evidenceLoading.set(true);
    this.evidenceRequest = this.guarded(
      this.context.api.get<Segment>(
        `${s.path}/transcript-revisions/${part(snap.transcriptRevisionId)}/segments/${part(id)}`,
      ),
    ).subscribe({
      next: (segment) => {
        this.evidence.set(segment);
        this.evidenceLoading.set(false);
      },
      error: (e) => {
        this.evidenceLoading.set(false);
        this.error.set(this.context.fail(e));
      },
    });
  }
  loadRevisions(reset = true) {
    const o = this.outcome(),
      s = this.context.scope();
    if (!o || !s) return;
    this.guarded(
      this.context.api.get<Page<Snapshot>>(
        `${s.path}/outcomes/${part(o.id)}/revisions`,
        reset ? {} : { cursor: this.revisionCursor() },
      ),
    ).subscribe({
      next: (p) => {
        this.revisions.set(reset ? p.items : uniqueRecords([...this.revisions(), ...p.items]));
        this.revisionCursor.set(p.nextCursor);
      },
      error: (e) => this.error.set(this.context.fail(e)),
    });
  }
  loadHistory(reset = true) {
    const o = this.outcome(),
      s = this.context.scope();
    if (!o || !s) return;
    this.guarded(
      this.context.api.get<Page<Activity>>(`${s.path}/activity`, {
        outcomeId: o.id,
        ...(reset ? {} : { cursor: this.eventCursor() }),
      }),
    ).subscribe({
      next: (p) => {
        this.events.set(reset ? p.items : uniqueRecords([...this.events(), ...p.items]));
        this.eventCursor.set(p.nextCursor);
      },
      error: (e) => this.error.set(this.context.fail(e)),
    });
  }
}
