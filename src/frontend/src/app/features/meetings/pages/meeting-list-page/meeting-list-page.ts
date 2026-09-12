import { ChangeDetectionStrategy, Component, inject } from '@angular/core';
import { RouterLink } from '@angular/router';
import { Meeting, SampleWorkspace } from '../../../../core/state/sample-workspace';
import { EmptyState } from '../../../../shared/ui/empty-state/empty-state';
import { Icon } from '../../../../shared/icon/icon';

@Component({
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [Icon, RouterLink, EmptyState],
  selector: 'app-meeting-list-page',
  styleUrl: './meeting-list-page.scss',
  templateUrl: './meeting-list-page.html',
})
export class MeetingListPage {
  protected readonly workspace = inject(SampleWorkspace);

  protected pendingCount(meeting: Meeting): number {
    return this.workspace.pendingOutcomes(meeting).length;
  }
}
