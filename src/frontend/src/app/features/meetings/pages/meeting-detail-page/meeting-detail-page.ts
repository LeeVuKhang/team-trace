import { ChangeDetectionStrategy, Component, computed, inject } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { SampleWorkspace } from '../../../../core/state/sample-workspace';
import { Icon } from '../../../../shared/icon/icon';
import { OutcomeCard } from '../../../review/ui/outcome-card/outcome-card';
import { PageHeader } from '../../../../shared/ui/page-header/page-header';
import { Button } from '../../../../shared/ui/button';

@Component({
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [PageHeader, Button, Icon, OutcomeCard, RouterLink],
  selector: 'app-meeting-detail-page',
  styleUrl: './meeting-detail-page.scss',
  templateUrl: './meeting-detail-page.html',
})
export class MeetingDetailPage {
  private readonly route = inject(ActivatedRoute);
  protected readonly workspace = inject(SampleWorkspace);
  private readonly params = toSignal(this.route.paramMap, {
    initialValue: this.route.snapshot.paramMap,
  });
  protected readonly meetingId = computed(() => this.params().get('meetingId') ?? '');
  protected readonly meeting = computed(() => this.workspace.meeting(this.meetingId()));
  protected readonly imported = computed(() => {
    const transcript = this.workspace.importedTranscript();
    return transcript?.id === this.meetingId() ? transcript : undefined;
  });
  protected readonly outcomes = computed(() => {
    const meeting = this.meeting();
    return meeting ? this.workspace.outcomes(meeting) : [];
  });
  protected readonly pendingCount = computed(() => {
    const meeting = this.meeting();
    return meeting ? this.workspace.pendingOutcomes(meeting).length : 0;
  });
  protected readonly confirmedTaskCount = computed(() => {
    const meeting = this.meeting();
    return meeting ? this.workspace.confirmedForMeeting(meeting).length : 0;
  });
}
