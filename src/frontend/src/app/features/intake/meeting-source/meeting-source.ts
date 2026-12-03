import { DatePipe } from '@angular/common';
import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  computed,
  afterRenderEffect,
  viewChild,
  ElementRef,
  inject,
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
import {
  IntakeApi,
  MeetingRecord,
  RevisionContent,
  RevisionRecord,
  intakeError,
} from '../intake-api';

@Component({
  selector: 'app-meeting-source',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    DatePipe,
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
  ],
  templateUrl: './meeting-source.html',
  styleUrl: './meeting-source.scss',
})
export class MeetingSource {
  private readonly api = inject(IntakeApi);
  private readonly activeRoute = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly destroy = inject(DestroyRef);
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
  private readonly segmentPage = signal<{ path: string; id: string; page: number } | null>(null);
  protected readonly targetSequence = computed(() => {
    const raw = this.query().get('segment');
    return raw && /^[1-9][0-9]{0,6}$/.test(raw) ? Number(raw) : null;
  });
  private readonly highlightedCue = viewChild<ElementRef<HTMLElement>>('highlightedCue');

  constructor() {
    afterRenderEffect(() => this.highlightedCue()?.nativeElement.focus());
  }

  protected readonly selected = computed(() => {
    const current = this.meetingData.hasValue() ? this.meetingData.value().revisions[0] : null;
    const id = this.query().get('revision') ?? current?.id;
    if (!id) return null;
    const path = this.path();
    const selection = this.segmentPage();
    return selection?.path === path && selection.id === id
      ? selection
      : {
          path,
          id,
          page: Math.floor(((this.targetSequence() ?? 1) - 1) / 200),
        };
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
  protected readonly uploading = signal(false);
  protected readonly archiving = signal(false);
  protected readonly busy = signal(false);
  protected readonly file = signal<File | null>(null);
  protected readonly reason = signal('');
  protected readonly message = signal('');
  protected readonly error = signal('');
  protected readonly fileError = signal('');
  protected readonly errorText = intakeError;

  protected openUpload(): void {
    this.file.set(null);
    this.reason.set('');
    this.error.set('');
    this.fileError.set('');
    this.uploading.set(true);
  }

  protected readonly dragging = signal(false);
  protected dragOver(event: DragEvent): void {
    if (this.busy()) return;
    event.preventDefault();
    this.dragging.set(true);
  }
  protected drop(event: DragEvent, input: HTMLInputElement): void {
    event.preventDefault();
    this.dragging.set(false);
    const files = event.dataTransfer?.files;
    if (this.busy() || !files?.length) return;
    input.files = files;
    this.pick(files.item(0));
  }
  protected fileSize(bytes: number): string {
    return bytes < 1024 ? bytes + ' B' : (bytes / 1024).toFixed(1) + ' KB';
  }
  protected choose(event: Event): void {
    this.pick((event.target as HTMLInputElement).files?.item(0) ?? null);
  }
  private pick(file: File | null): void {
    const valid =
      !file ||
      (file.size > 0 && file.size <= 2 * 1024 * 1024 && file.name.toLowerCase().endsWith('.vtt'));
    this.file.set(valid ? file : null);
    this.fileError.set(valid ? '' : 'Choose a non-empty VTT file of at most 2 MiB.');
  }

  protected async upload(): Promise<void> {
    const current = this.meetingData.hasValue() ? this.meetingData.value() : null;
    const file = this.file();
    if (
      !current ||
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
        this.segmentPage.set(null);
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
    this.segmentPage.set(null);
    void this.router.navigate([], { relativeTo: this.activeRoute, queryParams: { revision: id } });
  }

  protected moveSegments(delta: number): void {
    const current = this.selected();
    if (current) this.segmentPage.set({ ...current, page: current.page + delta });
  }

  protected readonly timestamp = formatTimestamp;
}
