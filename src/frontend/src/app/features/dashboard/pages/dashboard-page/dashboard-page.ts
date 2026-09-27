import { ChangeDetectionStrategy, Component, computed, inject } from '@angular/core';
import { RouterLink } from '@angular/router';
import { Meeting, SampleWorkspace, formatDueDate } from '../../../../core/state/sample-workspace';
import { Icon } from '../../../../shared/icon/icon';
import { EmptyState } from '../../../../shared/ui/empty-state/empty-state';
import { PageHeader } from '../../../../shared/ui/page-header/page-header';
import { Button } from '../../../../shared/ui/button';

@Component({
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [EmptyState, PageHeader, Button, Icon, RouterLink],
  selector: 'app-dashboard-page',
  styleUrl: './dashboard-page.scss',
  templateUrl: './dashboard-page.html',
})
export class DashboardPage {
  protected readonly today = new Intl.DateTimeFormat('en-US', {
    weekday: 'long',
    month: 'long',
    day: 'numeric',
  }).format(new Date());
  protected readonly workspace = inject(SampleWorkspace);
  protected readonly nextMeeting = computed(() => this.workspace.pendingMeetings().at(0));
  protected readonly remainingMeetings = computed(() => this.workspace.pendingMeetings().slice(1));
  protected readonly recentRecords = computed(() => this.workspace.records().slice(0, 2));
  protected readonly formatDueDate = formatDueDate;

  protected pendingCount(meeting: Meeting): number {
    return this.workspace.pendingOutcomes(meeting).length;
  }
}
