import { TestBed } from '@angular/core/testing';
import { HttpErrorResponse, provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestScheduler } from 'rxjs/testing';
import { of, takeUntil } from 'rxjs';
import { API_ORIGIN } from '../../core/auth/auth';
import { accountReturnUrl } from '../../core/auth/auth-models';
import { PendingAnalysis, ReviewApi, pollRun, reviewError } from './review-api';
import { Run } from './review-models';

const id = '11111111-2222-3333-4444-555555555555';
const deep = `/app/workspaces/${id}/meetings/${id}/outcomes/${id}?revision=${id}`;
describe('persisted review HTTP boundary', () => {
  let api: ReviewApi, http: HttpTestingController;
  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: API_ORIGIN, useValue: '' },
      ],
    });
    api = TestBed.inject(ReviewApi);
    http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => http.verify());
  it('sends exact versions/revision/source with fresh CSRF and cookie credentials', () => {
    const body = { expectedVersion: 3, expectedRevisionId: id, expectedTranscriptRevisionId: id };
    api.post('/w/meetings/m/outcomes/o/confirm', body).subscribe();
    const csrf = http.expectOne('/api/auth/csrf');
    expect(csrf.request.withCredentials).toBe(true);
    csrf.flush({ headerName: 'X-CSRF-Token', token: 'fresh' });
    const post = http.expectOne('/api/workspaces/w/meetings/m/outcomes/o/confirm');
    expect(post.request.withCredentials).toBe(true);
    expect(post.request.headers.get('X-CSRF-Token')).toBe('fresh');
    expect(post.request.body).toEqual(body);
    post.flush({});
  });
  it('cancels a request and cannot POST after cancelled CSRF preparation', () => {
    const sub = api.post('/w/meetings', {}).subscribe();
    const csrf = http.expectOne('/api/auth/csrf');
    sub.unsubscribe();
    expect(csrf.cancelled).toBe(true);
    http.expectNone('/api/workspaces/w/meetings');
  });
  it('rejects an unexpected CSRF header without sending a mutation', () => {
    const error = vi.fn();
    api.post('/w/meetings', {}).subscribe({ error });
    http.expectOne('/api/auth/csrf').flush({ headerName: 'Authorization', token: 'bad' });
    expect(error).toHaveBeenCalled();
    http.expectNone('/api/workspaces/w/meetings');
  });
  it('encodes cursor and server filters without filtering a client-side page', () => {
    api
      .get('/w/meetings/m/outcomes', {
        analysisRunId: id,
        ownerState: 'Missing',
        dueState: 'Missing',
        cursor: '+/==',
        limit: 50,
      })
      .subscribe();
    const req = http.expectOne((r) => r.url === '/api/workspaces/w/meetings/m/outcomes');
    expect(req.request.params.get('cursor')).toBe('+/==');
    expect(req.request.params.get('ownerState')).toBe('Missing');
    expect(req.request.params.get('dueState')).toBe('Missing');
    expect(req.request.withCredentials).toBe(true);
    req.flush({ items: [], nextCursor: null });
  });
  it.each([401, 403, 404, 409, 503])(
    'maps status %s without trusting arbitrary ProblemDetails titles',
    (status) => {
      const text = reviewError(
        new HttpErrorResponse({
          status,
          error: { code: 'ConfigurationUnavailable', title: 'private <script>payload</script>' },
        }),
      );
      expect(text).not.toContain('private');
      expect(text).not.toContain('<script>');
      expect(text.length).toBeGreaterThan(10);
    },
  );
});
describe('analysis request identity and polling', () => {
  it('retains exact request input/key across ambiguous retries, then creates a new deliberate key', () => {
    const pending = new PendingAnalysis();
    const first = pending.begin('source-a', 3);
    expect(pending.begin('source-b', 8)).toBe(first);
    expect(first.transcriptRevisionId).toBe('source-a');
    expect(first.expectedMeetingVersion).toBe(3);
    pending.clear();
    expect(pending.begin('source-a', 3).requestKey).not.toBe(first.requestKey);
  });
  it('stops on terminal success after exponential polling intervals', () => {
    const scheduler = new TestScheduler((a, b) => expect(a).toEqual(b));
    let calls = 0;
    scheduler.run(({ expectObservable }) => {
      const values = ['Queued', 'Running', 'Succeeded'].map((status) => ({ status }) as Run);
      expectObservable(pollRun(() => of(values[calls++]), 1)).toBe('ab-(c|)', {
        a: values[0],
        b: values[1],
        c: values[2],
      });
    });
    expect(calls).toBe(3);
  });
  it('keeps polling long runs and cancels on route or visibility teardown', () => {
    const scheduler = new TestScheduler((a, b) => expect(a).toEqual(b));
    let bounded = 0,
      cancelled = 0;
    scheduler.run(({ hot, expectObservable }) => {
      pollRun(() => {
        bounded++;
        return of({ status: 'Running' } as Run);
      }, 1)
        .pipe(takeUntil(hot('230000ms x')))
        .subscribe();
      const run = { status: 'Queued' } as Run;
      expectObservable(
        pollRun(() => {
          cancelled++;
          return of(run);
        }, 1).pipe(takeUntil(hot('--x'))),
      ).toBe('aa|', { a: run });
    });
    expect(bounded).toBeGreaterThan(20);
    expect(cancelled).toBe(2);
  });
});
describe('deep-link return URL allowlist', () => {
  it.each([
    deep,
    `/app/workspaces/${id}/meetings/${id}`,
    `/app/workspaces/${id}/meetings/${id}/runs/${id}`,
    '/app/workspaces/' + id + '/meetings',
    `/app/workspaces/${id}/meetings/${id}/transcript`,
    `/app/workspaces/${id}/meetings/${id}/transcript?revision=${id}`,
    '/app/workspaces/' + id + '/home',
    '/app/workspaces/' + id + '/review',
    `/app/workspaces/${id}/meetings/${id}/transcript?revision=${id}&segment=201`,
    '/app/workspaces/' + id + '/history',
    '/app/workspaces/' + id + '/settings/integrations',
    '/app/workspaces/' + id + '/integrations',
    '/app/workspaces/' + id + '/integrations/jira-cloud',
    '/app/workspaces/' + id + '/decisions?meetingId=' + id,
  ])('retains the exact allowed route %s', (path) => expect(accountReturnUrl(path)).toBe(path));
  it.each([
    '//attacker.test',
    'https://attacker.test',
    deep + '&returnUrl=//attacker.test',
    `/app/workspaces/${id}/meetings/${id}/transcript?revision=${id}&returnUrl=//attacker.test`,
    deep.replace('/outcomes/', '/%2f%2fattacker/'),
    deep.replace('/meetings/', '/../meetings/'),
    `/app/workspaces/${id}/meetings/${id}/transcript?revision=${id}&segment=0`,
    deep + '#fragment',
    deep.replace(id, 'bad-id'),
    '/app/workspaces/%252f%252fattacker',
    deep + '\n',
    deep + '\u2028',
  ])('rejects %s', (path) => expect(accountReturnUrl(path)).toBe('/account/profile'));
});
