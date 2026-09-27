import { ChangeDetectionStrategy, Component, inject } from '@angular/core';
import { RouterLink } from '@angular/router';
import { SampleWorkspace } from '../../../../core/state/sample-workspace';
import { Icon } from '../../../../shared/icon/icon';
import { EmptyState } from '../../../../shared/ui/empty-state/empty-state';
import { PageHeader } from '../../../../shared/ui/page-header/page-header';
import { Button } from '../../../../shared/ui/button';

@Component({
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [EmptyState, PageHeader, Button, Icon, RouterLink],
  selector: 'app-review-queue-page',
  styleUrl: './review-queue-page.scss',
  templateUrl: './review-queue-page.html',
})
export class ReviewQueuePage {
  protected readonly workspace = inject(SampleWorkspace);
}
