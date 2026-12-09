import { formatTimestamp } from '../../../shared/format-timestamp';
import { Activity, activityLabel, Outcome } from '../../persisted-review/review-models';
import { DatePipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { rxResource } from '@angular/core/rxjs-interop';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { WorkspaceSession } from '../../../core/state/workspace-session';
import { Icon, IconName } from '../../../shared/icon/icon';
import { Button } from '../../../shared/ui/button';
import { EmptyState } from '../../../shared/ui/empty-state/empty-state';
import { Feedback } from '../../../shared/ui/feedback/feedback';
import { Loading } from '../../../shared/ui/loading/loading';
import { StatusTag } from '../../../shared/ui/status-tag/status-tag';
import { PageHeader } from '../../../shared/ui/page-header/page-header';
import { ReviewApi } from '../../persisted-review/review-api';
import { MeetingListItem, intakeError } from '../intake-api';

interface InboxMeeting {
  meetingId: string;
  title: string;
  date: string;
  draftCount: number;
  nextOutcomeId: string;
}
interface InboxPage {
  items: InboxMeeting[];
  totalMeetings: number;
  hasMore: boolean;
}

@Component({
  selector: 'app-workspace-overview',
  imports: [
    DatePipe,
    RouterLink,
    Icon,
    Button,
    EmptyState,
    Feedback,
    Loading,
    PageHeader,
    StatusTag,
  ],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './workspace-overview.html',
  styleUrl: './workspace-overview.scss',
})
export class WorkspaceOverview {
  protected readonly space = inject(WorkspaceSession);
  private readonly api = inject(ReviewApi);
  protected readonly inbox = inject(ActivatedRoute).snapshot.data['inbox'] === true;
  protected readonly page = signal(0);
  protected readonly queue = rxResource({
    params: () => ({ path: this.space.path(), page: this.page() }),
    stream: ({ params }) =>
      this.api.get<InboxPage>(params.path + '/review-inbox', { page: params.page }),
  });
  protected readonly timestamp = formatTimestamp;
  protected readonly preview = rxResource({
    params: () => {
      const next = !this.inbox && this.queue.hasValue() ? this.queue.value().items[0] : null;
      return next
        ? this.space.path() + '/meetings/' + next.meetingId + '/outcomes/' + next.nextOutcomeId
        : undefined;
    },
    stream: ({ params }) => this.api.get<Outcome>(params),
  });

  protected readonly recent = rxResource({
    params: () => (this.inbox ? undefined : this.space.path()),
    stream: ({ params }) =>
      this.api.get<MeetingListItem[]>(params + '/meetings', { state: 'active' }),
  });
  protected readonly activity = rxResource({
    params: () => (this.inbox ? undefined : this.space.path()),
    stream: ({ params }) =>
      this.api.get<(Activity & { meetingTitle: string | null })[]>(params + '/activity'),
  });
  protected readonly activityLabel = activityLabel;
  protected readonly today = new Date();
  protected readonly previewLimit = 4;
  protected readonly recentMeetings = computed(() =>
    this.recent.hasValue() ? this.recent.value().slice(0, this.previewLimit) : [],
  );
  protected readonly transcriptsAdded = computed(
    () => this.recentMeetings().filter((meeting) => meeting.hasTranscript).length,
  );
  protected readonly errorText = intakeError;
  protected readonly canAddMeeting = computed(
    () => !!this.space.access()?.canWrite && !this.space.workspace()?.archivedAt,
  );
  /** Home with no meetings at all: show guided first steps instead of an empty inbox. */
  protected readonly firstRun = computed(
    () =>
      !this.inbox &&
      !this.page() &&
      !this.space.workspace()?.archivedAt &&
      this.recent.hasValue() &&
      this.recent.value().length === 0,
  );
  protected readonly steps: { icon: IconName; title: string; text: string }[] = [
    {
      icon: 'meeting',
      title: 'Create a meeting',
      text: 'Give it a title and, optionally, a date.',
    },
    {
      icon: 'upload',
      title: 'Add the transcript',
      text: 'Upload the WebVTT (.vtt) file exported from your meeting tool.',
    },
    {
      icon: 'inbox',
      title: 'Review the drafts',
      text: 'Check suggested decisions and tasks against the transcript evidence.',
    },
    {
      icon: 'checkCircle',
      title: 'Confirm and hand off',
      text: 'Confirm what is right, then send tasks to Jira when it is connected.',
    },
  ];
  protected contentExcerpt(draft: Outcome) {
    return draft.latestRevision.evidence.find((item) => item.purpose === 'Content');
  }

  protected outcomeLink(item: InboxMeeting): string[] {
    return [this.space.route(), 'meetings', item.meetingId, 'outcomes', item.nextOutcomeId];
  }
}
