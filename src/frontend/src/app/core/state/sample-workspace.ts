import { Injectable, computed, signal } from '@angular/core';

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

interface WorkspaceState {
  version: 2;
  meetings: Meeting[];
  records: ConfirmedTask[];
  auditEvents: AuditEvent[];
}

const STORAGE_KEY = 'teamtrace-sample-workspace-v2';

function proposedOutcome(
  id: string,
  kind: Exclude<OutcomeKind, 'task'>,
  title: string,
  speaker: string,
  initials: string,
  timestamp: string,
  quote: string,
): ReviewOutcome {
  return {
    id,
    kind,
    title,
    owner: '',
    due: '',
    speaker,
    initials,
    timestamp,
    quote,
    status: 'pending',
    original: { title, owner: '', due: '' },
  };
}

function proposedTask(
  id: string,
  title: string,
  owner: string,
  due: string,
  speaker: string,
  initials: string,
  timestamp: string,
  quote: string,
): ProposedTask {
  return {
    id,
    kind: 'task',
    title,
    owner,
    due,
    speaker,
    initials,
    timestamp,
    quote,
    status: 'pending',
    original: { title, owner, due },
  };
}

function createSeed(): WorkspaceState {
  return {
    version: 2,
    meetings: [
      {
        id: 'sprint-12',
        title: 'Sprint 12 planning',
        date: 'Today',
        time: '10:00 AM',
        duration: '42 min',
        participants: 6,
        source: 'Teams transcript',
        summary:
          'The team aligned on the onboarding handoff, the release checklist, and the next round of accessibility checks.',
        summaryOutcome: proposedOutcome(
          's12-summary',
          'summary',
          'The team aligned on onboarding, release readiness, and accessibility follow-up.',
          'Meeting summary',
          'MS',
          '00:00–42:00',
          'The summary is supported by the linked task evidence across this meeting.',
        ),
        decisions: [
          proposedOutcome(
            's12-decision-1',
            'decision',
            'Use the updated onboarding flow for the next sprint handoff',
            'Linh Nguyen',
            'LN',
            '14:32',
            'I’ll share the updated onboarding flow with the team by Thursday, so engineering can pick it up next sprint.',
          ),
        ],
        tasks: [
          proposedTask(
            's12-1',
            'Share the updated onboarding flow',
            'Linh Nguyen',
            '2026-09-10',
            'Linh Nguyen',
            'LN',
            '14:32',
            'I’ll share the updated onboarding flow with the team by Thursday, so engineering can pick it up next sprint.',
          ),
          proposedTask(
            's12-2',
            'Draft the Sprint 12 release checklist',
            'Minh Tran',
            '2026-09-09',
            'Minh Tran',
            'MT',
            '22:08',
            'I can put together the release checklist by Wednesday. I’ll include the deployment checks we missed last time.',
          ),
          proposedTask(
            's12-3',
            'Check keyboard navigation in the new onboarding flow',
            'Huy Le',
            '2026-09-11',
            'Huy Le',
            'HL',
            '28:41',
            'Once Linh shares the updated flow on Thursday, I’ll check keyboard navigation and report back on Friday.',
          ),
          proposedTask(
            's12-4',
            'Share the API error format with the design team',
            'An Pham',
            '',
            'An Pham',
            'AP',
            '33:17',
            'I’ll share our API error format with design so the error messages can match. I haven’t settled on a day for that yet.',
          ),
        ],
      },
      {
        id: 'design-sync',
        title: 'Product design sync',
        date: 'Today',
        time: '9:00 AM',
        duration: '28 min',
        participants: 4,
        source: 'Uploaded transcript',
        summary: 'The design team reviewed empty states and prepared the next usability session.',
        summaryOutcome: proposedOutcome(
          'ds-summary',
          'summary',
          'The design team reviewed empty states and prepared the next usability session.',
          'Meeting summary',
          'MS',
          '00:00–28:00',
          'The summary combines the linked discussion about empty states and usability planning.',
        ),
        decisions: [
          proposedOutcome(
            'ds-decision-1',
            'decision',
            'Revise the empty-state guidance before the usability session',
            'Linh Nguyen',
            'LN',
            '08:14',
            'I’ll revise the empty-state guidance by Wednesday, using the wording we agreed on today.',
          ),
        ],
        tasks: [
          proposedTask(
            'ds-1',
            'Revise the empty-state guidance',
            'Linh Nguyen',
            '2026-09-09',
            'Linh Nguyen',
            'LN',
            '08:14',
            'I’ll revise the empty-state guidance by Wednesday, using the wording we agreed on today.',
          ),
          proposedTask(
            'ds-2',
            'Prepare the usability session outline',
            'Huy Le',
            '2026-09-10',
            'Huy Le',
            'HL',
            '16:20',
            'I’ll prepare the usability session outline and share it on Thursday for feedback.',
          ),
        ],
      },
      {
        id: 'engineering',
        title: 'Engineering standup',
        date: 'Today',
        time: '8:30 AM',
        duration: '16 min',
        participants: 5,
        source: 'Teams transcript',
        summary: 'The team discussed a retry issue affecting transcript imports.',
        summaryOutcome: proposedOutcome(
          'en-summary',
          'summary',
          'The team discussed a retry issue affecting transcript imports.',
          'Meeting summary',
          'MS',
          '00:00–16:00',
          'The retry issue was the only actionable topic captured in this meeting.',
        ),
        decisions: [],
        tasks: [
          proposedTask(
            'en-1',
            'Investigate the transcript import retry issue',
            'Minh Tran',
            '',
            'Minh Tran',
            'MT',
            '05:48',
            'I’ll investigate the transcript import retry issue. I need to reproduce it before I can commit to a fix date.',
          ),
        ],
      },
    ],
    records: [
      {
        ...proposedTask(
          'record-1',
          'Finalize the transcript upload requirements',
          'Minh Tran',
          '2026-09-08',
          'Minh Tran',
          'MT',
          '18:06',
          'I’ll finalize the transcript upload requirements by next Tuesday, September 8.',
        ),
        meetingId: 'platform-weekly',
        meeting: 'Platform weekly sync',
        reviewer: 'Khang',
        when: 'Friday',
        status: 'confirmed',
      },
      {
        ...proposedTask(
          'record-2',
          'Share the first round of usability findings',
          'Linh Nguyen',
          '2026-09-09',
          'Linh Nguyen',
          'LN',
          '11:23',
          'I’ll share the first round of usability findings next Wednesday, September 9.',
        ),
        meetingId: 'research-check-in',
        meeting: 'Research check-in',
        reviewer: 'Khang',
        when: 'Friday',
        status: 'confirmed',
      },
    ],
    auditEvents: [
      {
        id: 'audit-record-1',
        meetingId: 'platform-weekly',
        outcomeId: 'record-1',
        type: 'confirmed',
        title: 'Task confirmed',
        description: 'Finalize the transcript upload requirements',
        actor: 'Khang',
        when: 'Friday',
      },
      {
        id: 'audit-record-2',
        meetingId: 'research-check-in',
        outcomeId: 'record-2',
        type: 'confirmed',
        title: 'Task confirmed',
        description: 'Share the first round of usability findings',
        actor: 'Khang',
        when: 'Friday',
      },
    ],
  };
}

function loadState(): WorkspaceState {
  try {
    const saved = globalThis.sessionStorage?.getItem(STORAGE_KEY);
    if (!saved) return createSeed();

    const parsed = JSON.parse(saved) as Partial<WorkspaceState>;
    if (
      parsed.version === 2 &&
      Array.isArray(parsed.meetings) &&
      Array.isArray(parsed.records) &&
      Array.isArray(parsed.auditEvents)
    ) {
      return parsed as WorkspaceState;
    }
  } catch {
    // Storage is optional for this local sample workspace.
  }

  return createSeed();
}

@Injectable({ providedIn: 'root' })
export class SampleWorkspace {
  private readonly state = signal<WorkspaceState>(loadState());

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
          reviewer: 'Khang',
          when: outcome.reviewedAt ?? 'Recently',
        })),
    ),
    ...this.state().records.map((record) => ({
      ...record,
      meetingId: record.meetingId ?? '',
    })),
  ]);
  readonly importedTranscript = signal<ImportedTranscript | null>(null);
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
          };
          confirmedRecord = {
            ...confirmedTask,
            meetingId: meeting.id,
            meeting: meeting.title,
            reviewer: 'Khang',
            when: 'Just now',
          };
          return confirmedTask;
        }),
      };
    });

    if (!confirmedRecord) return false;

    this.state.update((state) => ({
      ...state,
      meetings,
      records: [confirmedRecord!, ...state.records],
    }));
    this.persist();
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

    this.state.update((state) => ({ ...state, meetings }));
    this.persist();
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
    this.importedTranscript.set(transcript);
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
    this.state.update((state) => ({ ...state, meetings }));
    this.persist();
    return true;
  }

  private addAuditEvent(
    event: Omit<AuditEvent, 'id' | 'actor' | 'when'> & Partial<Pick<AuditEvent, 'actor' | 'when'>>,
  ): void {
    const auditEvent: AuditEvent = {
      ...event,
      id: 'audit-' + Date.now() + '-' + this.state().auditEvents.length,
      actor: event.actor ?? 'Khang',
      when: event.when ?? 'Just now',
    };
    this.state.update((state) => ({
      ...state,
      auditEvents: [auditEvent, ...state.auditEvents],
    }));
    this.persist();
  }

  private outcomeLabel(kind: OutcomeKind): string {
    return kind === 'summary' ? 'Summary' : kind === 'decision' ? 'Decision' : 'Task';
  }

  private persist(): void {
    try {
      globalThis.sessionStorage?.setItem(STORAGE_KEY, JSON.stringify(this.state()));
    } catch {
      // The sample remains usable when browser storage is unavailable.
    }
  }
}

export function formatDueDate(due: string): string {
  if (!due) return 'Not stated';

  return new Date(due + 'T12:00:00').toLocaleDateString('en-US', {
    month: 'short',
    day: 'numeric',
  });
}
