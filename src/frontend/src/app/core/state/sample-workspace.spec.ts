import { TestBed } from '@angular/core/testing';
import { SampleWorkspace } from './sample-workspace';

describe('SampleWorkspace', () => {
  let service: SampleWorkspace;

  beforeEach(() => {
    sessionStorage.clear();
    TestBed.configureTestingModule({});
    service = TestBed.inject(SampleWorkspace);
  });

  afterEach(() => sessionStorage.clear());

  it('starts with three meetings waiting for review', () => {
    expect(service.pendingMeetings()).toHaveLength(3);
  });

  it('adds only a confirmed draft to handoff records', () => {
    const meeting = service.meeting('sprint-12')!;
    const task = service.pendingTasks(meeting)[0];

    expect(
      service.confirmTask(meeting.id, task.id, {
        title: task.title,
        owner: task.owner,
        due: task.due,
      }),
    ).toBe(true);

    expect(service.handoffRecords(meeting.id).map((record) => record.id)).toContain(task.id);
  });

  it('keeps rejected drafts out of handoff records', () => {
    const meeting = service.meeting('design-sync')!;
    const task = service.pendingTasks(meeting)[0];

    expect(service.rejectTask(meeting.id, task.id)).toBe(true);

    expect(service.handoffRecords(meeting.id).map((record) => record.id)).not.toContain(task.id);
  });

  it('does not confirm a task without a description', () => {
    const meeting = service.meeting('engineering')!;
    const task = service.pendingTasks(meeting)[0];

    expect(
      service.confirmTask(meeting.id, task.id, {
        title: '  ',
        owner: task.owner,
        due: task.due,
      }),
    ).toBe(false);
    expect(service.pendingTasks(service.meeting(meeting.id)!)).toHaveLength(1);
  });

  it('saves draft changes without changing the source or confirming the outcome', () => {
    const meeting = service.meeting('sprint-12')!;
    const outcome = meeting.summaryOutcome;
    const originalTitle = outcome.original.title;

    expect(
      service.saveOutcomeDraft(meeting.id, outcome.id, {
        title: 'A clearer draft summary',
        owner: '',
        due: '',
      }),
    ).toBe(true);

    const saved = service.outcome(meeting.id, outcome.id)!;
    expect(saved.title).toBe('A clearer draft summary');
    expect(saved.status).toBe('pending');
    expect(saved.original.title).toBe(originalTitle);
    expect(service.auditEvents()[0].type).toBe('draft_saved');
  });

  it('confirms a non-task outcome without making it eligible for handoff', () => {
    const meeting = service.meeting('design-sync')!;
    const outcome = meeting.decisions[0];
    const handoffCount = service.handoffRecords().length;

    expect(service.confirmOutcome(meeting.id, outcome.id)).toBe(true);

    expect(service.outcome(meeting.id, outcome.id)?.status).toBe('confirmed');
    expect(service.confirmedOutcomes().map((item) => item.id)).toContain(outcome.id);
    expect(service.handoffRecords()).toHaveLength(handoffCount);
  });

  it('records a copied handoff preview in history', () => {
    const record = service.records()[0];

    service.recordHandoffPreview(undefined, [record.id]);

    expect(service.auditEvents()[0].type).toBe('handoff_previewed');
    expect(service.auditEvents()[0].description).toContain('1 confirmed task');
  });
});
