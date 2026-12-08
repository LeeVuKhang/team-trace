import { DatePipe, NgTemplateOutlet } from '@angular/common';
import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  Injector,
  computed,
  afterNextRender,
  afterRenderEffect,
  viewChild,
  ElementRef,
  inject,
  linkedSignal,
  resource,
  signal,
} from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { WorkspaceSession } from '../../../core/state/workspace-session';
import { formatTimestamp } from '../../../shared/format-timestamp';
import { Icon } from '../../../shared/icon/icon';
import { Button } from '../../../shared/ui/button';
import { Dialog } from '../../../shared/ui/dialog/dialog';
import { EmptyState } from '../../../shared/ui/empty-state/empty-state';
import { Feedback } from '../../../shared/ui/feedback/feedback';
import { FormField } from '../../../shared/ui/form-field/form-field';
import { Loading } from '../../../shared/ui/loading/loading';
import { PageHeader } from '../../../shared/ui/page-header/page-header';
import { StatusTag } from '../../../shared/ui/status-tag/status-tag';
import { TranscriptPicker } from '../../../shared/ui/transcript-picker/transcript-picker';
import {
  IntakeApi,
  MeetingRecord,
  RevisionContent,
  RevisionRecord,
  intakeError,
} from '../intake-api';

@Component({
  selector: 'app-meeting-source',
  host: { '[class.tt-narrow]': 'firstTranscript() || !!meetingData.error()' },
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    DatePipe,
    NgTemplateOutlet,
    FormsModule,
    RouterLink,
    Icon,
    Button,
    Dialog,
    EmptyState,
    Feedback,
    FormField,
    Loading,
    PageHeader,
    StatusTag,
    TranscriptPicker,
  ],
  templateUrl: './meeting-source.html',
  styleUrl: './meeting-source.scss',
})
export class MeetingSource {
  private readonly api = inject(IntakeApi);
  private readonly activeRoute = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly destroy = inject(DestroyRef);
  private readonly injector = inject(Injector);
  private readonly params = toSignal(this.activeRoute.paramMap, { requireSync: true });
  private readonly query = toSignal(this.activeRoute.queryParamMap, { requireSync: true });
  protected readonly space = inject(WorkspaceSession);
  protected readonly meetingId = computed(() => this.params().get('meetingId') ?? '');
  protected readonly meetingLink = computed(() => [
    this.space.route(),
    'meetings',
    this.meetingId(),
  ]);
  private readonly path = computed(
    () => this.space.path() + '/meetings/' + encodeURIComponent(this.meetingId()),
  );
  protected readonly meetingData = resource({
    params: this.path,
    loader: async ({ params: path }) => {
      const [meeting, revisions] = await Promise.all([
        this.api.read<MeetingRecord>(path),
        this.api.read<RevisionRecord[]>(path + '/transcript-revisions'),
      ]);
      return { meeting, revisions };
    },
  });
  protected readonly revisionPage = signal(0);
  protected readonly olderRevisions = resource({
    params: () =>
      this.revisionPage() > 0
        ? this.path() + '/transcript-revisions?page=' + this.revisionPage()
        : undefined,
    loader: ({ params }) => this.api.read<RevisionRecord[]>(params),
  });
  protected readonly previewLimit = 5;
  protected readonly segmentsPerPage = 200;
  protected readonly targetSequence = computed(() => {
    const raw = this.query().get('segment');
    return raw && /^[1-9][0-9]{0,6}$/.test(raw) ? Number(raw) : null;
  });
  private readonly revisionId = computed(() => {
    const current = this.meetingData.hasValue() ? this.meetingData.value().revisions[0] : null;
    return this.query().get('revision') ?? current?.id ?? null;
  });
  private readonly selection = computed(() => ({
    path: this.path(),
    revision: this.revisionId(),
    target: this.targetSequence(),
  }));
  private readonly segmentPage = linkedSignal({
    source: this.selection,
    computation: ({ target }) => Math.floor(((target ?? 1) - 1) / this.segmentsPerPage),
  });
  protected readonly expanded = linkedSignal({
    source: this.selection,
    computation: ({ target }) => target !== null,
  });
  private readonly highlightedCue = viewChild<ElementRef<HTMLElement>>('highlightedCue');
  private readonly cueList = viewChild<ElementRef<HTMLOListElement>>('cueList');

  constructor() {
    afterRenderEffect(() => this.highlightedCue()?.nativeElement.focus());
  }

  protected readonly selected = computed(() => {
    const id = this.revisionId();
    return id ? { path: this.path(), id, page: this.segmentPage() } : null;
  });
  protected readonly content = resource({
    params: () => this.selected() ?? undefined,
    loader: ({ params }) =>
      this.api.read<RevisionContent>(
        params.path +
          '/transcript-revisions/' +
          encodeURIComponent(params.id) +
          '?page=' +
          params.page,
      ),
  });
  protected readonly canUpload = computed(
    () =>
      !!this.space.access()?.canWrite &&
      this.meetingData.hasValue() &&
      !this.meetingData.value().meeting.archivedAt,
  );
  protected readonly firstTranscript = computed(
    () => this.meetingData.hasValue() && this.meetingData.value().revisions.length === 0,
  );
  protected readonly uploading = linkedSignal({ source: this.path, computation: () => false });
  protected readonly archiving = signal(false);
  protected readonly busy = signal(false);
  protected readonly file = linkedSignal<string, File | null>({
    source: this.path,
    computation: () => null,
  });
  protected readonly reason = linkedSignal({ source: this.path, computation: () => '' });
  protected readonly message = linkedSignal({ source: this.path, computation: () => '' });
  protected readonly error = linkedSignal({ source: this.path, computation: () => '' });
  protected readonly errorText = intakeError;

  protected openUpload(): void {
    this.closeUpload();
    this.uploading.set(true);
  }

  protected closeUpload(): void {
    this.file.set(null);
    this.reason.set('');
    this.error.set('');
    this.uploading.set(false);
  }

  protected async upload(): Promise<void> {
    const current = this.meetingData.hasValue() ? this.meetingData.value() : null;
    const file = this.file();
    if (
      !current ||
      this.meetingData.isLoading() ||
      !file ||
      !this.canUpload() ||
      (current.revisions.length && !this.reason().trim())
    )
      return;
    const form = new FormData();
    form.append('file', file);
    form.append('expectedVersion', String(current.meeting.version));
    form.append('reason', this.reason().trim());
    form.append('startAnalysis', 'true');
    await this.save(
      '/transcript-revisions',
      form,
      current.revisions.length ? 'Transcript replaced.' : 'Transcript added.',
    );
  }

  protected async archive(): Promise<void> {
    if (!this.space.access()?.canReview || !this.meetingData.hasValue()) return;
    await this.save(
      '/archive',
      { expectedVersion: this.meetingData.value().meeting.version },
      'Meeting archived.',
    );
  }

  private async save(endpoint: string, body: unknown, success: string): Promise<void> {
    if (this.busy()) return;
    const path = this.path();
    this.busy.set(true);
    this.error.set('');
    this.message.set('');
    try {
      const result = await this.api.write<{ jobId?: string; analysisErrorCode?: string } | null>(
        path + endpoint,
        body,
      );
      if (this.destroy.destroyed || path !== this.path()) return;
      this.uploading.set(false);
      this.archiving.set(false);
      this.revisionPage.set(0);
      if (endpoint === '/transcript-revisions') {
        this.closeUpload();
        if (result?.jobId) {
          await this.router.navigate([...this.meetingLink(), 'runs', result.jobId]);
          return;
        }
        await this.router.navigate([], { relativeTo: this.activeRoute, replaceUrl: true });
        if (this.destroy.destroyed || path !== this.path()) return;
      }
      this.meetingData.reload();
      this.message.set(success);
      if (result?.analysisErrorCode)
        this.error.set('Analysis could not start. Open the meeting to request analysis again.');
    } catch (error) {
      if (this.destroy.destroyed || path !== this.path()) return;
      this.error.set(intakeError(error));
      if (typeof error === 'object' && error !== null && 'status' in error && error.status === 409)
        this.meetingData.reload();
    } finally {
      this.busy.set(false);
    }
  }

  protected readRevision(id: string): void {
    if (id === this.revisionId() && this.targetSequence() === null) {
      this.segmentPage.set(0);
      this.expanded.set(false);
    }
    void this.router.navigate([], { relativeTo: this.activeRoute, queryParams: { revision: id } });
  }

  protected expandTranscript(): void {
    this.expanded.set(true);
    afterNextRender(
      () => {
        const nextCue = this.cueList()?.nativeElement.children.item(this.previewLimit);
        if (nextCue instanceof HTMLElement) nextCue.focus();
      },
      { injector: this.injector },
    );
  }

  protected moveSegments(delta: number): void {
    this.segmentPage.update((page) => page + delta);
  }

  protected readonly timestamp = formatTimestamp;
}
