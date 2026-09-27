import { ChangeDetectionStrategy, Component, inject } from '@angular/core';
import { RouterLink } from '@angular/router';
import { SampleWorkspace, formatDueDate } from '../../../../core/state/sample-workspace';
import { Icon } from '../../../../shared/icon/icon';
import { EmptyState } from '../../../../shared/ui/empty-state/empty-state';
import { PageHeader } from '../../../../shared/ui/page-header/page-header';
import { Button } from '../../../../shared/ui/button';

@Component({
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [EmptyState, PageHeader, Button, Icon, RouterLink],
  selector: 'app-confirmed-tasks-page',
  styleUrl: './confirmed-tasks-page.scss',
  templateUrl: './confirmed-tasks-page.html',
})
export class ConfirmedTasksPage {
  protected readonly workspace = inject(SampleWorkspace);
  protected readonly formatDueDate = formatDueDate;
}
