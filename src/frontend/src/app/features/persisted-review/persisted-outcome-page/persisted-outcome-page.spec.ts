import { TestBed } from '@angular/core/testing';
import { signal } from '@angular/core';
import { HttpErrorResponse } from '@angular/common/http';
import { ActivatedRoute, convertToParamMap, provideRouter } from '@angular/router';
import { ReplaySubject, Subject, of, throwError } from 'rxjs';
import { PersistedOutcomePage } from './persisted-outcome-page';
import { ReviewContext } from '../review-context';
import { Outcome, Snapshot } from '../review-models';
import { reviewError } from '../review-api';
const snapshot = (id = 'r1'): Snapshot => ({
  id,
  revisionNo: id === 'r1' ? 1 : 2,
  transcriptRevisionId: 's',
  title: 'Stored title',
  body: 'Text <img src=x onerror=alert(1)>',
  proposedOwnerText: null,
  proposedDueText: null,
  ownerMemberId: 'member',
  dueDate: null,
  actorUserId: null,
  createdAt: '2026-11-03T00:00:00Z',
  owner: {
    id: 'member',
    userId: 'user',
    displayName: 'Synthetic member',
    status: 'Active',
    userActive: true,
  },
  evidence: [
    {
      segmentId: 'segment',
      purpose: 'Content',
      sequenceNo: 201,
      speakerLabel: null,
      startMs: 0,
      endMs: 1000,
      content: 'Stored source',
    },
  ],
});
const outcome = (revision = 'r1'): Outcome => ({
  id: 'o',
  workspaceId: 'w',
  meetingId: 'm',
  transcriptRevisionId: 's',
  analysisRunId: 'run',
  origin: 'Ai',
  kind: 'Task',
  reviewStatus: 'Draft',
  version: revision === 'r1' ? 1 : 2,
  isOutdated: false,
  latestRevision: snapshot(revision),
  permittedActions: { correct: true, confirm: true, reject: true },
  possibleDuplicateOutcomeIds: [],
  duplicateCriterion: 'Warning',
  duplicateMatchesTruncated: false,
});
describe('persisted outcome safety', () => {
  function setup(historical = false) {
    const changes = new ReplaySubject<unknown>(1);
    const scope = {
      workspaceId: 'w',
      meetingId: 'm',
      path: '/w/meetings/m',
      base: '/app/workspaces/w/meetings/m',
    };
    changes.next(scope);
    const api = {
      get: vi.fn((path: string) =>
        of(
          path.endsWith('/outcomes/o')
            ? outcome()
            : path.endsWith('/revisions/r1')
              ? snapshot()
              : path.endsWith('/transcript-revisions/s')
                ? { segments: [] }
                : { items: [], nextCursor: null },
        ),
      ),
      post: vi.fn(() => throwError(() => new HttpErrorResponse({ status: 409 }))),
    };
    const context = {
      changes,
      reset: new Subject(),
      scope: signal(scope),
      currentSource: signal('s'),
      canWrite: signal(true),
      canReview: signal(true),
      api,
      fail: reviewError,
      refreshAccess: vi.fn(),
    };
    TestBed.configureTestingModule({
      imports: [PersistedOutcomePage],
      providers: [
        provideRouter([]),
        { provide: ReviewContext, useValue: context },
        {
          provide: ActivatedRoute,
          useValue: {
            paramMap: of(convertToParamMap({ outcomeId: 'o' })),
            queryParamMap: of(convertToParamMap(historical ? { revision: 'r1' } : {})),
          },
        },
      ],
    });
    const fixture = TestBed.createComponent(PersistedOutcomePage);
    fixture.detectChanges();
    return { fixture, component: fixture.componentInstance, api, context };
  }
  it('preserves unsaved content on 409, compares explicitly, and never replays Confirm automatically', () => {
    const { component: c, api } = setup();
    c.edit();
    c.changed({ ...c.draft(), title: 'My retained edit' });
    c.reason = 'Correction';
    c.save();
    expect(c.conflict()).toBe(true);
    c.discard();
    expect(c.editing()).toBe(true);
    expect(c.draft().title).toBe('My retained edit');
    expect(c.outcome()?.version).toBe(1);
    expect(api.post).toHaveBeenCalledTimes(1);
    api.get.mockImplementation((path: string) =>
      of(path.endsWith('/outcomes/o') ? outcome('r2') : { items: [], nextCursor: null }),
    );
    c.compare();
    expect(c.comparison()?.version).toBe(2);
    expect(c.draft().title).toBe('My retained edit');
    c.confirm();
    expect(api.post).toHaveBeenCalledTimes(1);
    c.rebase();
    expect(c.outcome()?.version).toBe(2);
    expect(c.draft().title).toBe('My retained edit');
    expect(c.canConfirm()).toBe(false);
    expect(api.post).toHaveBeenCalledTimes(1);
  });
  it('discards the draft editor changes without saving a revision', () => {
    const { component: c, api } = setup();
    c.edit();
    c.changed({ ...c.draft(), title: 'Unsaved title' });
    c.reason = 'Unsaved correction';
    c.discard();
    expect(c.editing()).toBe(false);
    expect(c.dirty()).toBe(false);
    expect(c.draft().title).toBe('Stored title');
    expect(c.reason).toBe('');
    c.save();
    expect(api.post).not.toHaveBeenCalled();
  });
  it('blocks review input while an explicitly requested reload is still pending', async () => {
    const { fixture, component: c, api } = setup();
    const pending = new Subject<Outcome>();
    api.get.mockImplementation((path: string) =>
      path.endsWith('/outcomes/o') ? pending : of({ items: [], nextCursor: null }),
    );
    c.reloadCurrent();
    fixture.detectChanges();
    await fixture.whenStable();
    expect(c.canReject()).toBe(false);
    expect(fixture.nativeElement.querySelector('textarea[name=rejectionReason]').disabled).toBe(
      true,
    );
    pending.next(outcome());
    pending.complete();
    fixture.detectChanges();
    await fixture.whenStable();
    expect(c.canReject()).toBe(true);
    expect(fixture.nativeElement.querySelector('textarea[name=rejectionReason]').disabled).toBe(
      false,
    );
  });
  it('renders model text as text and makes exact history read-only despite stale permission hints', () => {
    const { fixture, component: c, api } = setup(true);
    expect(c.historical()).toBe(true);
    expect(fixture.nativeElement.textContent).toContain('<img src=x');
    expect(fixture.nativeElement.querySelector('img')).toBeNull();
    c.confirm();
    c.reject();
    c.save();
    expect(api.post).not.toHaveBeenCalled();
    expect(api.get).toHaveBeenCalledWith('/w/meetings/m/outcomes/o/revisions/r1');
  });
});
