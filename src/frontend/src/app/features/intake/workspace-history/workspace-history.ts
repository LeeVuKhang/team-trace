import { DatePipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { rxResource } from '@angular/core/rxjs-interop';
import { RouterLink } from '@angular/router';
import { WorkspaceSession } from '../../../core/state/workspace-session';
import { Icon, IconName } from '../../../shared/icon/icon';
import { Button } from '../../../shared/ui/button';
import { EmptyState } from '../../../shared/ui/empty-state/empty-state';
import { Feedback } from '../../../shared/ui/feedback/feedback';
import { ListToolbar } from '../../../shared/ui/list-toolbar/list-toolbar';
import { PageHeader } from '../../../shared/ui/page-header/page-header';
import { Tabs } from '../../../shared/ui/tabs/tabs';
import { ReviewApi } from '../../persisted-review/review-api';
import { Activity, activityLabel } from '../../persisted-review/review-models';
import { intakeError } from '../intake-api';

interface WorkspaceActivity extends Activity {
  meetingId: string | null;
  meetingTitle: string | null;
  taskHandoffId: string | null;
  connectionId: string | null;
}

interface ActivityLink {
  path: string[];
  label: string;
  revision?: string;
}

@Component({
  selector: 'app-workspace-history',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    DatePipe,
    RouterLink,
    Icon,
    Button,
    EmptyState,
    Feedback,
    ListToolbar,
    PageHeader,
    Tabs,
  ],
  templateUrl: './workspace-history.html',
  styleUrl: './workspace-history.scss',
})
export class WorkspaceHistory {
  private readonly api = inject(ReviewApi);
  protected readonly space = inject(WorkspaceSession);
  protected readonly page = signal(0);
  protected readonly category = signal('all');
  protected readonly filters = [
    { value: 'all', label: 'All' },
    { value: 'meetings', label: 'Meetings' },
    { value: 'review', label: 'Reviews' },
    { value: 'integrations', label: 'Integrations' },
    { value: 'workspace', label: 'Workspace' },
  ];
  protected readonly activity = rxResource({
    params: () => ({ path: this.space.path(), page: this.page(), category: this.category() }),
    stream: ({ params }) =>
      this.api.get<WorkspaceActivity[]>(params.path + '/activity', {
        page: params.page,
        category: params.category,
      }),
  });
  protected readonly groups = computed(() => {
    if (!this.activity.hasValue()) return [];
    const groups = new Map<string, { date: string; events: WorkspaceActivity[] }>();
    for (const event of this.activity.value()) {
      const day = new Date(event.occurredAt).toDateString();
      const group = groups.get(day);
      if (group) group.events.push(event);
      else groups.set(day, { date: event.occurredAt, events: [event] });
    }
    return Array.from(groups.values());
  });
  protected readonly errorText = intakeError;

  protected filter(value: string): void {
    this.category.set(value);
    this.page.set(0);
  }

  protected canPageForward(): boolean {
    return this.page() < 10000 && this.activity.hasValue() && this.activity.value().length === 50;
  }

  protected dayLabel(value: string): string | null {
    const day = new Date(value).toDateString();
    const today = new Date();
    if (day === today.toDateString()) return 'Today';
    today.setDate(today.getDate() - 1);
    return day === today.toDateString() ? 'Yesterday' : null;
  }

  protected icon(event: WorkspaceActivity): IconName {
    if (event.taskHandoffId || event.connectionId) return 'link';
    if (event.outcomeId) return 'checkCircle';
    return event.meetingId ? 'meeting' : 'users';
  }

  protected actionText(event: WorkspaceActivity): string {
    if (event.action === 'HandoffSucceeded') return 'Task sent to Jira';
    if (event.action === 'HandoffFailed') return 'Jira delivery failed';
    if (event.action === 'HandoffUnknown') return 'Jira delivery needs verification';
    if (event.action === 'TranscriptRevised') return 'Transcript replaced';
    return activityLabel(event.action);
  }

  protected recordLink(event: WorkspaceActivity): ActivityLink | undefined {
    const base = this.space.route();
    if (event.meetingId) {
      const meeting = [base, 'meetings', event.meetingId];
      if (event.outcomeId && event.outcomeRevisionId)
        return {
          path: [...meeting, 'outcomes', event.outcomeId],
          revision: event.outcomeRevisionId,
          label: 'View outcome revision',
        };
      if (event.analysisRunId)
        return { path: [...meeting, 'runs', event.analysisRunId], label: 'View analysis' };
      if (event.transcriptRevisionId)
        return {
          path: [...meeting, 'transcript'],
          revision: event.transcriptRevisionId,
          label: 'View transcript',
        };
      return { path: meeting, label: 'View meeting' };
    }
    if (event.connectionId) return { path: [base, 'integrations'], label: 'View integrations' };
    if (event.action === 'MemberChanged')
      return { path: [base, 'settings', 'members'], label: 'View people' };
    return undefined;
  }
}
