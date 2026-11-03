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
import { FormsModule } from '@angular/forms';
import {
  Observable,
  Subject,
  finalize,
  forkJoin,
  takeUntil,
  timer,
  switchMap,
  take,
  Subscription,
} from 'rxjs';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { ReviewContext } from '../review-context';
import { part } from '../review-api';
import { Outcome, Page } from '../review-models';

export interface Connection {
  id: string;
  provider: string;
  baseUrl: string;
  projectId: string;
  issueTypeId: string;
  enabled: boolean;
  version: number;
}
interface Target {
  reference: string;
  baseUrl: string;
  projectId: string;
  issueTypeId: string;
  allowUnassigned: boolean;
}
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
  imports: [FormsModule],
  templateUrl: './handoff-panel.html',
  styleUrls: ['../review-ui.scss'],
})
export class HandoffPanel {
  readonly row = input.required<Outcome>();
  readonly changed = output<void>();
  readonly context = inject(ReviewContext);
  private readonly destroy = inject(DestroyRef);
  private readonly reset = new Subject<void>();
  private poll?: Subscription;
  readonly connections = signal<Connection[]>([]);
  readonly targets = signal<Target[]>([]);
  readonly records = signal<HandoffRecord[]>([]);
  readonly cursor = signal<string | null>(null);
  readonly connectionCursor = signal<string | null>(null);
  readonly preview = signal<Preview | null>(null);
  readonly busy = signal(false);
  readonly error = signal('');
  readonly pending = signal<HandoffRequest | null>(null);
  selected = '';
  targetReference = '';
  reason = '';
  candidateKey = '';
  readonly isOwner = computed(() => this.context.access()?.role === 'Owner');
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
  constructor() {
    effect(() => {
      this.row();
      this.context.scope();
      untracked(() => {
        this.reset.next();
        this.records.set([]);
        this.connections.set([]);
        this.targets.set([]);
        this.preview.set(null);
        this.pending.set(null);
        this.selected = '';
        this.error.set('');
        this.busy.set(false);
        if (this.context.scope()) this.refresh();
      });
    });
    this.destroy.onDestroy(() => {
      this.reset.next();
      this.reset.complete();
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
        connections: this.context.api.get<Page<Connection>>(
          `${this.workspace()}/integration-connections`,
        ),
        records: this.context.api.get<Page<HandoffRecord>>(this.path()),
      }),
    ).subscribe({
      next: (data) => {
        this.connections.set(data.connections.items);
        this.connectionCursor.set(data.connections.nextCursor);
        this.records.set(data.records.items);
        this.cursor.set(data.records.nextCursor);
      },
      error: (e) => this.error.set(this.context.fail(e)),
    });
  }
  moreConnections() {
    this.guarded(
      this.context.api.get<Page<Connection>>(`${this.workspace()}/integration-connections`, {
        cursor: this.connectionCursor(),
      }),
    ).subscribe({
      next: (page) => {
        this.connections.update((old) => [...old, ...page.items]);
        this.connectionCursor.set(page.nextCursor);
      },
      error: (e) => this.error.set(this.context.fail(e)),
    });
  }
  more() {
    this.guarded(
      this.context.api.get<Page<HandoffRecord>>(this.path(), { cursor: this.cursor() }),
    ).subscribe({
      next: (page) => {
        this.records.update((old) => [...old, ...page.items]);
        this.cursor.set(page.nextCursor);
      },
      error: (e) => this.error.set(this.context.fail(e)),
    });
  }
  loadTargets() {
    this.guarded(
      this.context.api.get<Target[]>(`${this.workspace()}/integration-targets`),
    ).subscribe({
      next: (value) => this.targets.set(value),
      error: (e) => this.error.set(this.context.fail(e)),
    });
  }
  createConnection() {
    if (this.isOwner() && this.context.canWrite() && this.targetReference)
      this.mutate(
        this.context.api.post(`${this.workspace()}/integration-connections`, {
          targetReference: this.targetReference,
        }),
      );
  }
  toggle(c: Connection) {
    if (this.isOwner() && this.context.canWrite())
      this.mutate(
        this.context.api.patch(`${this.workspace()}/integration-connections/${part(c.id)}`, {
          expectedVersion: c.version,
          enabled: !c.enabled,
        }),
      );
  }
  makePreview() {
    if (!this.canSend() || this.busy() || !this.selected) return;
    const row = this.row();
    const request: HandoffRequest = {
      connectionId: this.selected,
      expectedOutcomeVersion: row.version,
      outcomeRevisionId: row.latestRevision.id,
      idempotencyKey: crypto.randomUUID(),
    };
    this.busy.set(true);
    this.error.set('');
    this.guarded(this.context.api.post<Preview>(`${this.path()}/preview`, request))
      .pipe(finalize(() => this.busy.set(false)))
      .subscribe({
        next: (preview) => {
          this.preview.set(preview);
          this.pending.set({ ...request, expectedPayloadHash: preview.payloadHash });
        },
        error: (e) => this.error.set(this.context.fail(e)),
      });
  }
  cancelPreview() {
    this.preview.set(null);
    this.pending.set(null);
  }
  send() {
    const request = this.pending();
    if (request && this.canSend() && !this.busy())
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
  private mutate(request: Observable<unknown>, clearPreview = false) {
    if (this.busy()) return;
    this.busy.set(true);
    this.error.set('');
    this.poll?.unsubscribe();
    this.guarded(request)
      .pipe(finalize(() => this.busy.set(false)))
      .subscribe({
        next: () => {
          if (clearPreview) this.cancelPreview();
          this.changed.emit();
          this.refresh();
          this.poll = this.guarded(
            timer(1000, 1500).pipe(
              take(20),
              switchMap(() => this.context.api.get<Page<HandoffRecord>>(this.path())),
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
          this.error.set(this.context.fail(e));
          this.refresh();
        },
      });
  }
  link(record: HandoffRecord) {
    return verifiedJiraLink(record);
  }
}
