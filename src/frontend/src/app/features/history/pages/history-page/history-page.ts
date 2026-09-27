import { ChangeDetectionStrategy, Component, computed, inject } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { SampleWorkspace } from '../../../../core/state/sample-workspace';
import { Icon } from '../../../../shared/icon/icon';
import { StatusTag, StatusTone } from '../../../../shared/ui/status-tag/status-tag';
import { PageHeader } from '../../../../shared/ui/page-header/page-header';
import { Button } from '../../../../shared/ui/button';

@Component({
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [PageHeader, Button, Icon, RouterLink, StatusTag],
  selector: 'app-history-page',
  styleUrl: './history-page.scss',
  templateUrl: './history-page.html',
})
export class HistoryPage {
  private readonly route = inject(ActivatedRoute);
  protected readonly workspace = inject(SampleWorkspace);
  private readonly params = toSignal(this.route.paramMap, {
    initialValue: this.route.snapshot.paramMap,
  });
  protected readonly event = computed(() =>
    this.workspace.auditEvent(this.params().get('eventId') ?? ''),
  );
  protected readonly eventId = computed(() => this.params().get('eventId'));
  protected readonly meeting = computed(() => {
    const event = this.event();
    return event?.meetingId ? this.workspace.meeting(event.meetingId) : undefined;
  });

  protected tone(type: string): StatusTone {
    return type === 'confirmed' || type === 'handoff_previewed'
      ? 'confirmed'
      : type === 'rejected'
        ? 'rejected'
        : 'draft';
  }
}
