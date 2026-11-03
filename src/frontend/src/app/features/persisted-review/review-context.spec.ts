import { TestBed } from '@angular/core/testing';
import { signal } from '@angular/core';
import { HttpErrorResponse, provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { AuthService, API_ORIGIN } from '../../core/auth/auth';
import { ReviewContext } from './review-context';
describe('review scope isolation', () => {
  let ctx: ReviewContext, http: HttpTestingController;
  const session = signal({ status: 'authenticated' }),
    signingOut = signal(false);
  beforeEach(() => {
    session.set({ status: 'authenticated' });
    signingOut.set(false);
    TestBed.configureTestingModule({
      providers: [
        ReviewContext,
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: API_ORIGIN, useValue: '' },
        { provide: AuthService, useValue: { session, signingOut, refreshSession: vi.fn() } },
      ],
    });
    ctx = TestBed.inject(ReviewContext);
    http = TestBed.inject(HttpTestingController);
    TestBed.tick();
  });
  afterEach(() => http.verify());
  function complete(workspace: string, meeting: string) {
    http
      .expectOne(`/api/workspaces/${workspace}/review-access`)
      .flush({ role: 'Owner', canWrite: true, canReview: true, archivedAt: null });
    http.expectOne(`/api/workspaces/${workspace}`).flush({ id: workspace, name: workspace });
    http.expectOne(`/api/workspaces/${workspace}/meetings/${meeting}`).flush({
      id: meeting,
      title: meeting,
      version: 2,
      archivedAt: null,
      heldAt: null,
      timeZone: 'UTC',
    });
    http
      .expectOne(`/api/workspaces/${workspace}/meetings/${meeting}/transcript-revisions`)
      .flush([{ id: 'source', revisionNo: 1 }]);
  }
  it('cancels every older scope request before allowing new workspace data to render', () => {
    ctx.open('old', 'm1');
    const old = http.match(() => true);
    expect(old).toHaveLength(4);
    ctx.open('new', 'm2');
    expect(old.every((r) => r.cancelled)).toBe(true);
    complete('new', 'm2');
    expect(ctx.scope()?.workspaceId).toBe('new');
    expect(ctx.workspace()?.name).toBe('new');
    expect(ctx.meeting()?.title).toBe('m2');
  });
  it('clears all sensitive records and write access as soon as logout starts', () => {
    ctx.open('w', 'm');
    complete('w', 'm');
    expect(ctx.canWrite()).toBe(true);
    signingOut.set(true);
    TestBed.tick();
    expect(ctx.scope()).toBeNull();
    expect(ctx.workspace()).toBeNull();
    expect(ctx.meeting()).toBeNull();
    expect(ctx.sources()).toEqual([]);
    expect(ctx.canWrite()).toBe(false);
  });
  it.each([401, 403, 404])('clears the scope on permission/session loss %s', (status) => {
    ctx.open('w', 'm');
    complete('w', 'm');
    ctx.fail(new HttpErrorResponse({ status }));
    expect(ctx.scope()).toBeNull();
    expect(ctx.access()).toBeNull();
  });
});
