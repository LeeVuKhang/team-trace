import { DatePipe } from '@angular/common';
import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  Injector,
  afterNextRender,
  computed,
  inject,
  signal,
} from '@angular/core';
import { rxResource } from '@angular/core/rxjs-interop';
import { switchMap, timer } from 'rxjs';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { WorkspaceSession } from '../../core/state/workspace-session';
import { Icon } from '../../shared/icon/icon';
import { Button } from '../../shared/ui/button';
import { Dialog } from '../../shared/ui/dialog/dialog';
import { EmptyState } from '../../shared/ui/empty-state/empty-state';
import { Feedback } from '../../shared/ui/feedback/feedback';
import { FormField } from '../../shared/ui/form-field/form-field';
import { Loading } from '../../shared/ui/loading/loading';
import { PageHeader } from '../../shared/ui/page-header/page-header';
import { ListToolbar } from '../../shared/ui/list-toolbar/list-toolbar';
import { RecordSearch } from '../../shared/ui/record-search/record-search';
import { Tabs } from '../../shared/ui/tabs/tabs';
import { AuthService } from '../../core/auth/auth';
import { OutlookImport } from '../microsoft/outlook-import';
import { ReviewApi } from '../persisted-review/review-api';
import { StatusTag } from '../../shared/ui/status-tag/status-tag';
import { IntakeApi, MeetingListItem, MeetingRecord, intakeError } from './intake-api';

@Component({
  selector: 'app-intake-page',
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
    ListToolbar,
    RecordSearch,
    OutlookImport,
    Tabs,
  ],
  templateUrl: './intake-page.html',
})
export class IntakePage {
  private readonly api = inject(IntakeApi);
  private readonly readApi = inject(ReviewApi);
  private readonly router = inject(Router);
  private readonly destroy = inject(DestroyRef);
  private readonly injector = inject(Injector);
  protected readonly space = inject(WorkspaceSession);
  protected readonly auth = inject(AuthService);
  protected readonly outlook = signal<string | null>(null);
  private outlookTrigger: HTMLButtonElement | null = null;
  protected readonly page = this.space.meetingPage;
  protected readonly search = this.space.meetingSearch;
  protected readonly state = this.space.meetingState;
  protected readonly states = [
    { label: 'Current', value: 'active' },
    { label: 'Archived', value: 'archived' },
  ];
  protected readonly creating = signal(false);
  protected readonly saving = signal(false);
  protected readonly error = signal('');
  protected readonly title = signal('');
  protected readonly heldAt = signal('');
  protected readonly zone = Intl.DateTimeFormat().resolvedOptions().timeZone;
  protected readonly meetings = rxResource({
    params: () => ({
      path: this.space.path(),
      page: this.page(),
      state: this.state(),
      search: this.search().trim(),
    }),
    stream: ({ params }) =>
      timer(params.search ? 200 : 0).pipe(
        switchMap(() =>
          this.readApi.get<MeetingListItem[]>(params.path + '/meetings', {
            page: params.page,
            state: params.state,
            search: params.search,
          }),
        ),
      ),
  });
  protected readonly readError = computed(() => intakeError(this.meetings.error()));

  constructor() {
    // Links such as Home's "Create meeting" open the dialog directly via ?create=1.
    const route = inject(ActivatedRoute);
    if (route.snapshot.queryParamMap.has('create')) {
      void this.router.navigate([], {
        relativeTo: route,
        queryParams: { create: null },
        queryParamsHandling: 'merge',
        replaceUrl: true,
      });
      if (this.space.access()?.canWrite && !this.space.access()?.archivedAt) this.createDialog();
    }
  }
  protected openOutlook(trigger: HTMLButtonElement): void {
    this.outlookTrigger = trigger;
    trigger.focus();
    this.outlook.set(this.space.path());
  }
  protected closeOutlook(): void {
    this.outlook.set(null);
    const trigger = this.outlookTrigger;
    this.outlookTrigger = null;
    afterNextRender(
      () => {
        if (trigger?.isConnected) trigger.focus();
      },
      { injector: this.injector },
    );
  }
  protected async imported(meeting: string): Promise<void> {
    this.outlook.set(null);
    this.meetings.reload();
    await this.router.navigate([this.space.route(), 'meetings', meeting, 'transcript']);
  }
  protected changeState(state: string): void {
    this.state.set(state);
    this.page.set(0);
  }
  protected changeSearch(search: string): void {
    this.search.set(search);
    this.page.set(0);
  }
  protected canPageForward(): boolean {
    return this.page() < 10000 && this.meetings.hasValue() && this.meetings.value().length === 50;
  }
  protected createDialog(): void {
    this.title.set('');
    this.heldAt.set('');
    this.error.set('');
    this.creating.set(true);
  }
  protected async create(): Promise<void> {
    const title = this.title().trim();
    if (!title || title.length > 300 || this.saving() || !this.space.access()?.canWrite) return;
    const path = this.space.path();
    const route = this.space.route();
    const heldAt = this.heldAt();
    this.saving.set(true);
    this.error.set('');
    try {
      const meeting = await this.api.write<MeetingRecord>(path + '/meetings', {
        title,
        heldAt: heldAt ? new Date(heldAt).toISOString() : null,
        timeZone: this.zone,
      });
      if (!this.destroy.destroyed && path === this.space.path()) {
        this.creating.set(false);
        this.meetings.reload();
        await this.router.navigate([route, 'meetings', meeting.id, 'transcript']);
      }
    } catch (error) {
      this.error.set(intakeError(error));
    } finally {
      this.saving.set(false);
    }
  }
}
