import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRoute, RouterLink } from '@angular/router';
import {
  ConfirmedTask,
  SampleWorkspace,
  formatDueDate,
} from '../../../../core/state/sample-workspace';
import { Icon } from '../../../../shared/icon/icon';
import { Feedback } from '../../../../shared/ui/feedback/feedback';
import { PageHeader } from '../../../../shared/ui/page-header/page-header';
import { Button } from '../../../../shared/ui/button';

@Component({
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [Feedback, PageHeader, Button, Icon, RouterLink],
  selector: 'app-handoff-flow-page',
  styleUrl: './handoff-flow-page.scss',
  templateUrl: './handoff-flow-page.html',
})
export class HandoffFlowPage {
  private readonly route = inject(ActivatedRoute);
  protected readonly workspace = inject(SampleWorkspace);
  private readonly params = toSignal(this.route.paramMap, {
    initialValue: this.route.snapshot.paramMap,
  });
  protected readonly meetingId = computed(() => this.params().get('meetingId') ?? undefined);
  protected readonly meeting = computed(() => this.workspace.meeting(this.meetingId() ?? ''));
  protected readonly records = computed(() => this.workspace.handoffRecords(this.meetingId()));
  private readonly selectedIds = signal<string[] | null>(null);
  protected readonly selectedRecords = computed(() => {
    const ids = this.selectedIds();
    return ids === null
      ? this.records()
      : this.records().filter((record) => ids.includes(record.id));
  });
  protected readonly stage = signal<'select' | 'preview'>('select');
  protected readonly status = signal('');
  protected readonly summary = computed(() => this.handoffText(this.selectedRecords()));
  protected readonly formatDueDate = formatDueDate;

  protected isSelected(recordId: string): boolean {
    const ids = this.selectedIds();
    return ids === null || ids.includes(recordId);
  }

  protected toggle(recordId: string, event: Event): void {
    const checked = (event.target as HTMLInputElement).checked;
    const current = this.selectedIds() ?? this.records().map((record) => record.id);
    this.selectedIds.set(
      checked
        ? Array.from(new Set([...current, recordId]))
        : current.filter((id) => id !== recordId),
    );
    this.status.set('');
  }

  protected reviewHandoff(): void {
    if (!this.selectedRecords().length) {
      this.status.set('Select at least one confirmed task to continue.');
      return;
    }
    this.status.set('');
    this.stage.set('preview');
    window.scrollTo({ top: 0 });
  }

  protected editSelection(): void {
    this.status.set('');
    this.stage.set('select');
  }

  protected async copySummary(summaryElement: HTMLElement): Promise<void> {
    try {
      await navigator.clipboard.writeText(this.summary());
      this.workspace.recordHandoffPreview(
        this.meetingId(),
        this.selectedRecords().map((record) => record.id),
      );
      this.status.set('Summary copied. No tasks were sent to an external tool.');
    } catch {
      const selection = window.getSelection();
      const range = document.createRange();
      range.selectNodeContents(summaryElement);
      selection?.removeAllRanges();
      selection?.addRange(range);
      summaryElement.focus();
      this.status.set('The summary is selected. Use Ctrl+C or Command+C to copy it.');
    }
  }

  private handoffText(records: ConfirmedTask[]): string {
    return records
      .map((record, index) =>
        [
          index + 1 + '. ' + record.title,
          'Owner: ' + (record.owner || 'Not stated'),
          'Due: ' + (record.due || 'Not stated'),
          'Source: ' + record.meeting + ' / ' + record.speaker + ' / ' + record.timestamp,
          'Evidence: ' + record.quote,
          'Confirmed by: ' + record.reviewer,
        ].join('\n'),
      )
      .join('\n\n');
  }
}
