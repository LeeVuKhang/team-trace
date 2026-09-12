import { Injectable, computed, inject, signal } from '@angular/core';

import { WorkspaceDirectory } from './workspace-directory';

export type ReviewStatus = 'pending' | 'confirmed' | 'rejected';
export type OutcomeKind = 'summary' | 'decision' | 'task';
export type AuditEventType =
  'proposal' | 'draft_saved' | 'confirmed' | 'rejected' | 'handoff_previewed';

export interface OutcomeDraft {
  title: string;
  owner: string;
  due: string;
}

export interface ReviewOutcome extends OutcomeDraft {
  id: string;
  kind: OutcomeKind;
  speaker: string;
  initials: string;
  timestamp: string;
  quote: string;
  status: ReviewStatus;
  original: OutcomeDraft;
  savedAt?: string;
  reviewedAt?: string;
  reviewer?: string;
}

export interface ProposedTask extends ReviewOutcome {
  kind: 'task';
}

export interface Meeting {
  id: string;
  title: string;
  date: string;
  time: string;
  duration: string;
  participants: number;
  source: string;
  summary: string;
  summaryOutcome: ReviewOutcome;
  decisions: ReviewOutcome[];
  tasks: ProposedTask[];
}

export interface ConfirmedTask extends ProposedTask {
  meetingId?: string;
  meeting: string;
  reviewer: string;
  when: string;
}

export interface ConfirmedOutcome extends ReviewOutcome {
  meetingId: string;
  meeting: string;
  reviewer: string;
  when: string;
}

export interface ImportedTranscript {
  id: string;
  name: string;
  text: string;
}

export interface AuditEvent {
  id: string;
  meetingId?: string;
  outcomeId?: string;
  type: AuditEventType;
  title: string;
  description: string;
  actor: string;
  when: string;
}

@Injectable({ providedIn: 'root' })
export class SampleWorkspace {
  readonly directory = inject(WorkspaceDirectory);
  private readonly state = this.directory.active;
  path(path: string): string {
    return this.directory.path(path);
  }

  readonly meetings = computed(() => this.state().meetings);
  readonly records = computed(() => this.state().records);
  readonly pendingMeetings = computed(() =>
    this.state().meetings.filter((meeting) => this.pendingOutcomes(meeting).length > 0),
  );
  readonly auditEvents = computed(() => this.state().auditEvents);
  readonly confirmedOutcomes = computed<ConfirmedOutcome[]>(() => [
    ...this.state().meetings.flatMap((meeting) =>
      this.outcomes(meeting)
        .filter((outcome) => outcome.status === 'confirmed' && outcome.kind !== 'task')
        .map((outcome) => ({
          ...outcome,
          meetingId: meeting.id,
          meeting: meeting.title,
          reviewer: outcome.reviewer ?? 'Khang',
          when: outcome.reviewedAt ?? 'Recently',
        })),
    ),
    ...this.state().records.map((record) => ({
      ...record,
      meetingId: record.meetingId ?? '',
    })),
  ]);
  private readonly transcripts = signal<Record<string, ImportedTranscript>>({});
  readonly importedTranscript = computed(() => this.transcripts()[this.state().id] ?? null);
  readonly authPreviewName = signal('');

  meeting(meetingId: string): Meeting | undefined {
    return this.state().meetings.find((meeting) => meeting.id === meetingId);
  }

  outcomes(meeting: Meeting): ReviewOutcome[] {
    return [meeting.summaryOutcome, ...meeting.decisions, ...meeting.tasks];
  }

  outcome(meetingId: string, outcomeId: string): ReviewOutcome | undefined {
    const meeting = this.meeting(meetingId);
    return meeting ? this.outcomes(meeting).find((outcome) => outcome.id === outcomeId) : undefined;
  }

  pendingOutcomes(meeting: Meeting): ReviewOutcome[] {
    return this.outcomes(meeting).filter((outcome) => outcome.status === 'pending');
  }

  pendingTasks(meeting: Meeting): ProposedTask[] {
    return meeting.tasks.filter((task) => task.status === 'pending');
  }

  confirmedForMeeting(meeting: Meeting): ConfirmedTask[] {
    const taskIds = new Set(meeting.tasks.map((task) => task.id));
    return this.state().records.filter((record) => taskIds.has(record.id));
  }

  handoffRecords(meetingId?: string): ConfirmedTask[] {
    if (!meetingId) return this.state().records;

    const meeting = this.meeting(meetingId);
    return meeting ? this.confirmedForMeeting(meeting) : [];
  }

  saveOutcomeDraft(meetingId: string, outcomeId: string, details: OutcomeDraft): boolean {
    const title = details.title.trim();
    if (!title) return false;

    const updated = this.updateOutcome(meetingId, outcomeId, (outcome) => ({
      ...outcome,
      title,
      owner: details.owner.trim(),
      due: details.due,
      savedAt: 'Just now',
    }));
    if (!updated) return false;

    this.addAuditEvent({
      meetingId,
      outcomeId,
      type: 'draft_saved',
      title: 'Draft changes saved',
      description: title,
    });
    return true;
  }

  confirmOutcome(meetingId: string, outcomeId: string): boolean {
    const current = this.outcome(meetingId, outcomeId);
    if (!current || current.status !== 'pending') return false;
    if (current.kind === 'task') return this.confirmTask(meetingId, outcomeId, current);

    const updated = this.updateOutcome(meetingId, outcomeId, (outcome) => ({
      ...outcome,
      status: 'confirmed',
      reviewedAt: 'Just now',
      reviewer: this.directory.profile().name,
    }));
    if (!updated) return false;

    this.addAuditEvent({
      meetingId,
      outcomeId,
      type: 'confirmed',
      title: this.outcomeLabel(current.kind) + ' confirmed',
      description: current.title,
    });
    return true;
  }

  rejectOutcome(meetingId: string, outcomeId: string): boolean {
    const current = this.outcome(meetingId, outcomeId);
    if (!current || current.status !== 'pending') return false;
    if (current.kind === 'task') return this.rejectTask(meetingId, outcomeId);

    const updated = this.updateOutcome(meetingId, outcomeId, (outcome) => ({
      ...outcome,
      status: 'rejected',
      reviewedAt: 'Just now',
      reviewer: this.directory.profile().name,
    }));
    if (!updated) return false;

    this.addAuditEvent({
      meetingId,
      outcomeId,
      type: 'rejected',
      title: this.outcomeLabel(current.kind) + ' rejected',
      description: current.title,
    });
    return true;
  }

  confirmTask(
    meetingId: string,
    taskId: string,
    details: Pick<ProposedTask, 'title' | 'owner' | 'due'>,
  ): boolean {
    const title = details.title.trim();
    if (!title) return false;

    let confirmedRecord: ConfirmedTask | undefined;
    const meetings = this.state().meetings.map((meeting) => {
      if (meeting.id !== meetingId) return meeting;

      return {
        ...meeting,
        tasks: meeting.tasks.map((task) => {
          if (task.id !== taskId || task.status !== 'pending') return task;

          const confirmedTask: ProposedTask = {
            ...task,
            title,
            owner: details.owner.trim(),
            due: details.due,
            status: 'confirmed',
            reviewedAt: 'Just now',
            reviewer: this.directory.profile().name,
          };
          confirmedRecord = {
            ...confirmedTask,
            meetingId: meeting.id,
            meeting: meeting.title,
            reviewer: this.directory.profile().name,
            when: 'Just now',
          };
          return confirmedTask;
        }),
      };
    });

    if (!confirmedRecord) return false;

    this.directory.updateActive((state) => ({
      ...state,
      meetings,
      records: [confirmedRecord!, ...state.records],
    }));
    this.addAuditEvent({
      meetingId,
      outcomeId: taskId,
      type: 'confirmed',
      title: 'Task confirmed',
      description: title,
    });
    return true;
  }

  rejectTask(meetingId: string, taskId: string): boolean {
    const current = this.outcome(meetingId, taskId);
    let rejected = false;
    const meetings = this.state().meetings.map((meeting) => {
      if (meeting.id !== meetingId) return meeting;

      return {
        ...meeting,
        tasks: meeting.tasks.map((task) => {
          if (task.id !== taskId || task.status !== 'pending') return task;
          rejected = true;
          return { ...task, status: 'rejected' as const, reviewedAt: 'Just now' };
        }),
      };
    });

    if (!rejected) return false;

    this.directory.updateActive((state) => ({ ...state, meetings }));
    this.addAuditEvent({
      meetingId,
      outcomeId: taskId,
      type: 'rejected',
      title: 'Task rejected',
      description: current?.title ?? 'Task proposal',
    });
    return true;
  }

  recordHandoffPreview(meetingId: string | undefined, taskIds: string[]): void {
    const records = this.handoffRecords(meetingId).filter((record) => taskIds.includes(record.id));
    if (!records.length) return;
    this.addAuditEvent({
      meetingId,
      type: 'handoff_previewed',
      title: 'Handoff preview copied',
      description:
        records.length +
        ' confirmed ' +
        (records.length === 1 ? 'task' : 'tasks') +
        ' prepared for an external tool',
    });
  }

  auditEvent(eventId: string): AuditEvent | undefined {
    return this.state().auditEvents.find((event) => event.id === eventId);
  }

  setImportedTranscript(transcript: ImportedTranscript): void {
    this.transcripts.update((items) => ({ ...items, [this.state().id]: transcript }));
  }

  setAuthPreviewName(name: string): void {
    this.authPreviewName.set(name.trim().split(/\s+/)[0] ?? '');
  }

  private updateOutcome(
    meetingId: string,
    outcomeId: string,
    update: (outcome: ReviewOutcome) => ReviewOutcome,
  ): boolean {
    let changed = false;
    const meetings = this.state().meetings.map((meeting) => {
      if (meeting.id !== meetingId) return meeting;

      const apply = <T extends ReviewOutcome>(outcome: T): T => {
        if (outcome.id !== outcomeId || outcome.status !== 'pending') return outcome;
        changed = true;
        return update(outcome) as T;
      };

      return {
        ...meeting,
        summaryOutcome: apply(meeting.summaryOutcome),
        decisions: meeting.decisions.map(apply),
        tasks: meeting.tasks.map(apply),
      };
    });
    if (!changed) return false;
    this.directory.updateActive((state) => ({ ...state, meetings }));
    return true;
  }

  private addAuditEvent(
    event: Omit<AuditEvent, 'id' | 'actor' | 'when'> & Partial<Pick<AuditEvent, 'actor' | 'when'>>,
  ): void {
    const auditEvent: AuditEvent = {
      ...event,
      id: 'audit-' + Date.now() + '-' + this.state().auditEvents.length,
      actor: event.actor ?? this.directory.profile().name,
      when: event.when ?? 'Just now',
    };
    this.directory.updateActive((state) => ({
      ...state,
      auditEvents: [auditEvent, ...state.auditEvents],
      notifications: this.directory.preferences().activity
        ? [
            {
              id: 'notification-' + auditEvent.id,
              category: 'activity' as const,
              title: auditEvent.title,
              description: auditEvent.description,
              path: '/history/' + auditEvent.id,
              read: false,
            },
            ...state.notifications,
          ]
        : state.notifications,
    }));
  }

  private outcomeLabel(kind: OutcomeKind): string {
    return kind === 'summary' ? 'Summary' : kind === 'decision' ? 'Decision' : 'Task';
  }
}

export function formatDueDate(due: string): string {
  if (!due) return 'Not stated';

  return new Date(due + 'T12:00:00').toLocaleDateString('en-US', {
    month: 'short',
    day: 'numeric',
  });
}
