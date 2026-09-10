import { ChangeDetectionStrategy, Component, inject } from '@angular/core';
import { RouterLink } from '@angular/router';
import { SampleWorkspace } from '../../../../core/state/sample-workspace';
import { Icon } from '../../../../shared/icon/icon';

@Component({
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [Icon, RouterLink],
  selector: 'app-review-queue-page',
  styleUrl: './review-queue-page.scss',
  templateUrl: './review-queue-page.html',
})
export class ReviewQueuePage {
  protected readonly workspace = inject(SampleWorkspace);
}
