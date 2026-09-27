import {
  ChangeDetectionStrategy,
  Component,
  ElementRef,
  computed,
  inject,
  signal,
  viewChild,
} from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import {
  ReviewOutcome,
  SampleWorkspace,
  formatDueDate,
} from '../../../../core/state/sample-workspace';
import { Icon } from '../../../../shared/icon/icon';
import { StatusTag } from '../../../../shared/ui/status-tag/status-tag';
import { EvidencePanel } from '../../ui/evidence-panel/evidence-panel';
import { Feedback } from '../../../../shared/ui/feedback/feedback';
import { FormField } from '../../../../shared/ui/form-field/form-field';
import { PageHeader } from '../../../../shared/ui/page-header/page-header';
import { Button } from '../../../../shared/ui/button';

@Component({
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [Feedback, FormField, PageHeader, Button, EvidencePanel, Icon, RouterLink, StatusTag],
  selector: 'app-outcome-review-page',
  styleUrl: '../review-detail-page/review-detail-page.scss',
  templateUrl: './outcome-review-page.html',
})
export class OutcomeReviewPage {
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  protected readonly workspace = inject(SampleWorkspace);
  private readonly params = toSignal(this.route.paramMap, {
    initialValue: this.route.snapshot.paramMap,
  });
  protected readonly meeting = computed(() =>
    this.workspace.meeting(this.params().get('meetingId') ?? ''),
  );
  protected readonly outcome = computed(() =>
    this.workspace.outcome(
      this.params().get('meetingId') ?? '',
      this.params().get('outcomeId') ?? '',
    ),
  );
  protected readonly outcomes = computed(() => {
    const meeting = this.meeting();
    return meeting ? this.workspace.outcomes(meeting) : [];
  });
  protected readonly position = computed(() => {
    const outcome = this.outcome();
    const index = outcome ? this.outcomes().findIndex((item) => item.id === outcome.id) : -1;
    return index + 1;
  });
  protected readonly editing = signal(false);
  protected readonly error = signal('');
  protected readonly announcement = signal('');
  protected readonly formatDueDate = formatDueDate;
  private readonly titleInput = viewChild.required<ElementRef<HTMLTextAreaElement>>('title');
  private readonly ownerInput = viewChild.required<ElementRef<HTMLInputElement>>('owner');
  private readonly dueInput = viewChild.required<ElementRef<HTMLInputElement>>('due');

  protected kindLabel(outcome: ReviewOutcome): string {
    return outcome.kind === 'summary'
      ? 'Summary'
      : outcome.kind === 'decision'
        ? 'Decision'
        : 'Task';
  }

  protected startEditing(): void {
    this.error.set('');
    this.editing.set(true);
  }

  protected cancelEditing(): void {
    this.error.set('');
    this.editing.set(false);
  }

  protected saveDraft(): void {
    const meeting = this.meeting();
    const outcome = this.outcome();
    if (!meeting || !outcome) return;
    const title = this.titleInput().nativeElement;
    const owner = this.ownerInput().nativeElement;
    const due = this.dueInput().nativeElement;
    if (!title.value.trim()) {
      this.error.set('Add a clear description before saving this draft.');
      title.focus();
      return;
    }

    if (
      this.workspace.saveOutcomeDraft(meeting.id, outcome.id, {
        title: title.value,
        owner: owner.value,
        due: due.value,
      })
    ) {
      this.error.set('');
      this.editing.set(false);
      this.announcement.set('Draft changes saved. The source evidence was not changed.');
    }
  }

  protected confirm(): void {
    const meeting = this.meeting();
    const outcome = this.outcome();
    if (!meeting || !outcome) return;
    if (!this.workspace.confirmOutcome(meeting.id, outcome.id)) return;
    this.announcement.set(this.kindLabel(outcome) + ' confirmed.');
    void this.openNext(meeting.id);
  }

  protected reject(): void {
    const meeting = this.meeting();
    const outcome = this.outcome();
    if (!meeting || !outcome) return;
    if (!this.workspace.rejectOutcome(meeting.id, outcome.id)) return;
    this.announcement.set(this.kindLabel(outcome) + ' rejected.');
    void this.openNext(meeting.id);
  }

  private async openNext(meetingId: string): Promise<void> {
    const meeting = this.workspace.meeting(meetingId);
    const next = meeting ? this.workspace.pendingOutcomes(meeting).at(0) : undefined;
    await this.router.navigate(
      next
        ? [this.workspace.path('/review'), meetingId, next.id]
        : [this.workspace.path('/review'), meetingId],
    );
    window.scrollTo({ top: 0 });
  }
}
