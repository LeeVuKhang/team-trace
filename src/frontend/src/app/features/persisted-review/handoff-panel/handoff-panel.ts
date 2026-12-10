import { Button } from '../../../shared/ui/button';
import { Dialog } from '../../../shared/ui/dialog/dialog';
import {
  Component,
  DestroyRef,
  computed,
  effect,
  inject,
  input,
  output,
  signal,
  untracked,
} from '@angular/core';
import { RouterLink } from '@angular/router';
import { FormsModule } from '@angular/forms';
import {
  Observable,
  Subject,
  finalize,
  forkJoin,
  map,
  of,
  takeUntil,
  timer,
  switchMap,
  take,
  Subscription,
} from 'rxjs';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { ReviewContext } from '../review-context';
import { part } from '../review-api';
import { Outcome, Page, uniqueRecords } from '../review-models';
import {
  JiraConnection,
  jiraProvider,
  jiraSite,
  readJiraConnections,
} from '../../integrations/jira-integration';

export interface HandoffSnapshot {
  title: string;
  body: string;
  dueDate: string | null;
  assigneeId: string | null;
  projectId: string;
  issueTypeId: string;
  revisionId: string;
  ownerMemberId: string;
}
export interface HandoffRecord {
  id: string;
  connectionId: string;
  outcomeRevisionId: string;
  status: 'Pending' | 'Sending' | 'Succeeded' | 'Failed' | 'Unknown';
  version: number;
  attemptCount: number;
  snapshot: HandoffSnapshot;
  baseUrl: string;
  errorCode: string | null;
  externalId: string | null;
  externalUrl: string | null;
}
interface Preview {
  snapshot: HandoffSnapshot;
  payloadHash: string;
  usesJiraDefaultAssignee?: boolean;
  baseUrl: string;
}
interface HandoffRequest {
  connectionId: string;
  expectedOutcomeVersion: number;
  outcomeRevisionId: string;
  idempotencyKey: string;
  expectedPayloadHash?: string;
}

export function verifiedJiraLink(record: HandoffRecord): string | null {
  if (record.status !== 'Succeeded' || !record.externalId || !record.externalUrl) return null;
  try {
    const base = new URL(record.baseUrl),
      link = new URL(record.externalUrl);
    return base.protocol === 'https:' &&
      /^[a-z0-9][a-z0-9-]*\.atlassian\.net$/.test(base.hostname) &&
      !base.username &&
      !base.password &&
      !base.port &&
      link.origin === base.origin &&
      !link.username &&
      !link.password &&
      !link.search &&
      !link.hash &&
      /^\/browse\/[A-Z][A-Z0-9_]*-[1-9][0-9]*$/.test(link.pathname)
      ? link.href
      : null;
  } catch {
    return null;
  }
}
@Component({
  selector: 'app-handoff-panel',
  imports: [Button, Dialog, FormsModule, RouterLink],
  templateUrl: './handoff-panel.html',
  styleUrls: ['../review-ui.scss', './handoff-panel.scss'],
})
export class HandoffPanel {
  readonly row = input.required<Outcome>();
  readonly changed = output<void>();
  readonly context = inject(ReviewContext);
  private readonly destroy = inject(DestroyRef);
  private readonly reset = new Subject<void>();
  private readonly previewDismissed = new Subject<void>();
  private poll?: Subscription;
  readonly connections = signal<JiraConnection[]>([]);
  readonly connectionsLoaded = signal(false);
  readonly project = computed(() =>
    this.connections().length === 1 ? this.connections()[0] : undefined,
  );
  readonly jiraSite = jiraSite;
  readonly records = signal<HandoffRecord[]>([]);
  readonly cursor = signal<string | null>(null);
  readonly preview = signal<Preview | null>(null);
  readonly previewOpen = signal(false);
  readonly previewError = signal('');
  readonly busy = signal(false);
  readonly error = signal('');
  readonly pending = signal<HandoffRequest | null>(null);
  readonly sending = computed(() => this.busy() && !!this.pending());
  reason = '';
  candidateKey = '';
  readonly isOwner = computed(() => this.context.access()?.role === 'Owner');
  readonly settings = computed(() => [
    '/app/workspaces',
    this.context.scope()?.workspaceId,
    'integrations',
    jiraProvider,
  ]);
  readonly canReconcile = computed(
    () =>
      ['Owner', 'Manager'].includes(this.context.access()?.role ?? '') &&
      !this.context.refreshing(),
  );
  readonly canSend = computed(
    () =>
      this.context.canReview() &&
      this.row().reviewStatus === 'Confirmed' &&
      !this.row().isOutdated &&
      this.row().transcriptRevisionId === this.context.currentSource() &&
      this.row().latestRevision.owner?.status === 'Active' &&
      !!this.row().latestRevision.owner?.userActive,
  );
  readonly delivered = computed(() => {
    const connection = this.project();
    const revision = this.row().latestRevision.id;
    return this.records().find(
      (record) =>
        record.status === 'Succeeded' &&
        record.connectionId === connection?.id &&
        record.outcomeRevisionId === revision,
    );
  });
  readonly canPreview = computed(
    () => this.canSend() && this.connectionsLoaded() && !!this.project() && !this.delivered(),
  );
  constructor() {
    effect(() => {
      this.row();
      this.context.scope();
      untracked(() => {
        this.reset.next();
        this.records.set([]);
        this.connections.set([]);
        this.connectionsLoaded.set(false);
        this.closePreview();
        this.error.set('');
        this.busy.set(false);
        if (this.context.scope()) this.refresh();
      });
    });
    this.destroy.onDestroy(() => {
      this.reset.next();
      this.reset.complete();
      this.previewDismissed.complete();
    });
  }
  private path() {
    return `${this.context.scope()!.path}/outcomes/${part(this.row().id)}/handoffs`;
  }
  private workspace() {
    return `/${part(this.context.scope()!.workspaceId)}`;
  }
  private guarded<T>(request: Observable<T>) {
    return request.pipe(
      takeUntil(this.reset),
      takeUntil(this.context.reset),
      takeUntilDestroyed(this.destroy),
    );
  }
  refresh() {
    if (!this.context.scope()) return;
    this.guarded(
      forkJoin({
        connections: readJiraConnections(this.context.api, this.workspace()),
        records: this.context.api.get<Page<HandoffRecord>>(this.path()),
      }).pipe(
        switchMap(({ connections, records }) =>
          this.withProjectDelivery(
            records,
            connections.items.length === 1 ? connections.items[0].id : undefined,
          ).pipe(map((page) => ({ connections, records: page }))),
        ),
      ),
    ).subscribe({
      next: (data) => {
        this.connections.set(data.connections.items);
        this.connectionsLoaded.set(true);
        this.records.set(data.records.items);
        this.cursor.set(data.records.nextCursor);
      },
      error: (e) => this.error.set(this.context.fail(e)),
    });
  }
  private withProjectDelivery(page: Page<HandoffRecord>, connectionId?: string) {
    if (
      !page.nextCursor ||
      !connectionId ||
      page.items.some((record) => record.connectionId === connectionId)
    )
      return of(page);
    return this.context.api
      .get<Page<HandoffRecord>>(this.path(), { connectionId })
      .pipe(map((matched) => ({ ...page, items: [...page.items, ...matched.items] })));
  }
  more() {
    this.guarded(
      this.context.api.get<Page<HandoffRecord>>(this.path(), { cursor: this.cursor() }),
    ).subscribe({
      next: (page) => {
        this.records.update((old) => uniqueRecords([...old, ...page.items]));
        this.cursor.set(page.nextCursor);
      },
      error: (e) => this.error.set(this.context.fail(e)),
    });
  }
  makePreview(trigger?: HTMLElement) {
    const connection = this.project();
    if (!this.canPreview() || this.busy() || this.previewOpen() || !connection) return;
    trigger?.focus({ preventScroll: true });
    const row = this.row();
    const request: HandoffRequest = {
      connectionId: connection.id,
      expectedOutcomeVersion: row.version,
      outcomeRevisionId: row.latestRevision.id,
      idempotencyKey: crypto.randomUUID(),
    };
    this.busy.set(true);
    this.previewOpen.set(true);
    this.guarded(this.context.api.post<Preview>(`${this.path()}/preview`, request))
      .pipe(
        takeUntil(this.previewDismissed),
        finalize(() => this.busy.set(false)),
      )
      .subscribe({
        next: (preview) => {
          this.preview.set(preview);
          this.pending.set({ ...request, expectedPayloadHash: preview.payloadHash });
        },
        error: (e) => this.previewError.set(this.context.fail(e)),
      });
  }
  cancelPreview() {
    if (!this.sending()) this.closePreview();
  }

  private closePreview() {
    this.previewDismissed.next();
    this.previewOpen.set(false);
    this.preview.set(null);
    this.pending.set(null);
    this.previewError.set('');
  }
  send() {
    const request = this.pending();
    if (
      this.previewOpen() &&
      request &&
      this.canPreview() &&
      request.connectionId === this.project()?.id &&
      request.outcomeRevisionId === this.row().latestRevision.id &&
      !this.busy()
    )
      this.mutate(this.context.api.post<HandoffRecord>(this.path(), request), true);
  }
  retry(record: HandoffRecord) {
    if (this.canSend() && this.reason.trim() && this.reason.length <= 1000)
      this.mutate(
        this.context.api.post(`${this.path()}/${part(record.id)}/retry`, {
          expectedVersion: record.version,
          reason: this.reason,
        }),
      );
  }
  reconcile(record: HandoffRecord) {
    if (this.canReconcile())
      this.mutate(
        this.context.api.post(`${this.path()}/${part(record.id)}/reconcile`, {
          expectedVersion: record.version,
          candidateKey: this.candidateKey.trim() || null,
        }),
      );
  }
  private mutate(request: Observable<unknown>, fromPreview = false) {
    if (this.busy()) return;
    this.busy.set(true);
    const error = fromPreview ? this.previewError : this.error;
    error.set('');
    this.poll?.unsubscribe();
    this.guarded(request)
      .pipe(finalize(() => this.busy.set(false)))
      .subscribe({
        next: () => {
          if (fromPreview) this.closePreview();
          this.changed.emit();
          this.refresh();
          this.poll = this.guarded(
            timer(1000, 1500).pipe(
              take(20),
              switchMap(() =>
                this.context.api
                  .get<Page<HandoffRecord>>(this.path())
                  .pipe(switchMap((page) => this.withProjectDelivery(page, this.project()?.id))),
              ),
            ),
          ).subscribe({
            next: (page) => {
              this.records.set(page.items);
              this.cursor.set(page.nextCursor);
            },
            error: (e) => this.error.set(this.context.fail(e)),
          });
        },
        error: (e) => {
          error.set(this.context.fail(e));
          this.refresh();
        },
      });
  }
  link(record: HandoffRecord) {
    return verifiedJiraLink(record);
  }
}
