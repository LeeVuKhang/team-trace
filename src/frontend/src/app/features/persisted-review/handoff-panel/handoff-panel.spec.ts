import { provideRouter } from '@angular/router';
import { TestBed } from '@angular/core/testing';
import { signal } from '@angular/core';
import { HttpErrorResponse } from '@angular/common/http';
import { Subject, of, throwError } from 'rxjs';
import { HandoffPanel, HandoffRecord, verifiedJiraLink } from './handoff-panel';
import { ReviewContext } from '../review-context';
import { Outcome } from '../review-models';
import { reviewError } from '../review-api';

describe('Jira handoff safety', () => {
  const snapshot = {
    title: 'Reviewed',
    body: 'Synthetic',
    dueDate: null,
    assigneeId: null,
    projectId: '10000',
    issueTypeId: '10001',
    revisionId: 'revision',
    ownerMemberId: 'member',
  };
  const record = {
    id: 'handoff',
    connectionId: 'connection',
    outcomeRevisionId: 'revision',
    status: 'Succeeded',
    version: 3,
    attemptCount: 1,
    snapshot,
    baseUrl: 'https://fixture.atlassian.net',
    errorCode: null,
    externalId: '10001',
    externalUrl: 'https://fixture.atlassian.net/browse/TEST-1',
  } as HandoffRecord;
  function setup(role = 'Owner') {
    const api = {
      get: vi.fn((path: string) =>
        of({
          items: path.endsWith('/integration-connections')
            ? [
                {
                  id: 'connection',
                  baseUrl: record.baseUrl,
                  projectId: '10000',
                  issueTypeId: '10001',
                  enabled: true,
                },
              ]
            : [],
          nextCursor: null,
        }),
      ),
      post: vi.fn((_path: string, _body: unknown) =>
        of({ snapshot, payloadHash: 'hash', baseUrl: record.baseUrl }),
      ),
      patch: vi.fn(() => of({})),
    };
    const context = {
      api,
      scope: signal({ path: '/w/meetings/m', workspaceId: 'w' }),
      reset: new Subject<void>(),
      access: signal({ role, canReview: role === 'Owner' || role === 'Manager' }),
      refreshing: signal(false),
      currentSource: signal('source'),
      canWrite: signal(role !== 'Viewer'),
      canReview: signal(role === 'Owner' || role === 'Manager'),
      fail: reviewError,
    };
    TestBed.configureTestingModule({
      imports: [HandoffPanel],
      providers: [provideRouter([]), { provide: ReviewContext, useValue: context }],
    });
    const fixture = TestBed.createComponent(HandoffPanel);
    fixture.componentRef.setInput('row', {
      id: 'outcome',
      version: 3,
      reviewStatus: 'Confirmed',
      transcriptRevisionId: 'source',
      isOutdated: false,
      latestRevision: { id: 'revision', owner: { status: 'Active', userActive: true } },
    } as Outcome);
    fixture.detectChanges();
    return { fixture, panel: fixture.componentInstance, api, context };
  }
  it('retries a lost response with the exact preview hash and idempotency key', () => {
    const { panel, api } = setup();
    panel.makePreview();
    const request = panel.pending();
    expect(request?.expectedPayloadHash).toBe('hash');
    api.post.mockImplementation(() => throwError(() => new HttpErrorResponse({ status: 0 })));
    panel.send();
    expect(panel.previewError()).not.toBe('');
    panel.send();
    expect(api.post.mock.calls[1][1]).toBe(request);
    expect(api.post.mock.calls[2][1]).toBe(request);
    expect(panel.pending()).toBe(request);
  });
  it('dismisses a loading preview without sending or accepting a late response', () => {
    const { panel, api } = setup();
    const response = new Subject<{
      snapshot: typeof snapshot;
      payloadHash: string;
      baseUrl: string;
    }>();
    api.post.mockReturnValue(response);
    panel.makePreview();
    expect(panel.previewOpen()).toBe(true);
    expect(panel.busy()).toBe(true);
    panel.cancelPreview();
    response.next({ snapshot, payloadHash: 'late', baseUrl: record.baseUrl });
    panel.send();
    expect(panel.previewOpen()).toBe(false);
    expect(panel.busy()).toBe(false);
    expect(panel.pending()).toBeNull();
    expect(api.post).toHaveBeenCalledTimes(1);
    expect(api.post.mock.calls[0][0]).toMatch(/\/handoffs\/preview$/);
  });
  it('guards the active submission against duplicate sends and dismissal', () => {
    const { panel, api } = setup();
    panel.makePreview();
    const response = new Subject<never>();
    api.post.mockReturnValue(response);
    panel.send();
    panel.send();
    panel.cancelPreview();
    expect(panel.sending()).toBe(true);
    expect(panel.previewOpen()).toBe(true);
    expect(api.post).toHaveBeenCalledTimes(2);
    response.complete();
  });
  it('blocks Member/Viewer create and prevents stale-source send', () => {
    const { panel, context, api } = setup('Member');
    panel.makePreview();
    expect(api.post).not.toHaveBeenCalled();
    context.canReview.set(true);
    context.currentSource.set('new-source');
    panel.makePreview();
    expect(api.post).not.toHaveBeenCalled();
  });
  it('requires a single enabled Jira project before previewing a new delivery', () => {
    const { panel, api } = setup();
    expect(api.get).toHaveBeenCalledWith('/w/integration-connections', {
      provider: 'jira-cloud',
      enabledOnly: true,
    });
    const [project] = panel.connections();
    panel.connections.set([project, { ...project, id: 'different' }]);
    panel.makePreview();
    expect(api.post).not.toHaveBeenCalled();
  });
  it('cancels pending IO and clears stored data on scope loss', () => {
    const { panel, context, fixture } = setup();
    panel.records.set([record]);
    context.reset.next();
    context.scope.set(null as never);
    fixture.detectChanges();
    expect(panel.records()).toEqual([]);
    expect(panel.pending()).toBeNull();
  });
  it('uses reconcile for Unknown and never creates from a reconciliation action', () => {
    const { panel, api } = setup();
    panel.reconcile({ ...record, status: 'Unknown' });
    expect(api.post.mock.calls[0][0]).toContain('/handoffs/handoff/reconcile');
    expect(panel.pending()).toBeNull();
  });
  it('only links verified same-origin HTTPS Jira issues', () => {
    expect(verifiedJiraLink(record)).toBe(record.externalUrl);
    for (const externalUrl of [
      'javascript:alert(1)',
      'https://evil.test/browse/TEST-1',
      'https://user:password@fixture.atlassian.net/browse/TEST-1',
      'https://fixture.atlassian.net/browse/TEST-1?redirect=evil',
    ])
      expect(verifiedJiraLink({ ...record, externalUrl })).toBeNull();
    expect(verifiedJiraLink({ ...record, status: 'Unknown' })).toBeNull();
  });
});
