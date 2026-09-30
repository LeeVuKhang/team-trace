import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { API_ORIGIN, AUTH_NAVIGATE, AuthService } from './auth';

const identity = {
  provider: 'google',
  issuer: 'https://accounts.google.com',
  subject: 'test-user',
  name: null,
  email: null,
};

describe('AuthService', () => {
  let auth: AuthService;
  let http: HttpTestingController;
  const navigate = vi.fn();
  beforeEach(() => {
    navigate.mockReset();
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: API_ORIGIN, useValue: 'https://localhost:7080' },
        { provide: AUTH_NAVIGATE, useValue: navigate },
      ],
    });
    auth = TestBed.inject(AuthService);
    http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => {
    http.verify();
    vi.useRealTimers();
  });
  const url = (path: string) => `https://localhost:7080/api/auth/${path}`;
  async function signIn() {
    const pending = auth.refreshSession();
    http.expectOne(url('me')).flush(identity);
    await pending;
  }

  it('coalesces session checks and restores identity only from the API', async () => {
    const first = auth.refreshSession(),
      second = auth.refreshSession();
    expect(first).toBe(second);
    const request = http.expectOne(url('me'));
    expect(request.request.withCredentials).toBe(true);
    request.flush(identity);
    expect((await first).status).toBe('authenticated');
    expect(auth.identity()?.name).toBeNull();
    expect(auth.identity()?.email).toBeNull();
    const next = auth.refreshSession();
    http.expectOne(url('me')).flush(null, { status: 401, statusText: 'Unauthorized' });
    expect((await next).status).toBe('anonymous');
    expect(auth.identity()).toBeNull();
  });

  it.each([0, 403, 500, 503])(
    'treats HTTP %s as unavailable rather than signed out',
    async (status) => {
      await signIn();
      const pending = auth.refreshSession();
      const request = http.expectOne(url('me'));
      if (status === 0) request.error(new ProgressEvent('error'));
      else request.flush({}, { status, statusText: 'Failure' });
      expect((await pending).status).toBe('unavailable');
      expect(auth.identity()).toBeNull();
    },
  );

  it('times out a session check and permits retry', async () => {
    vi.useFakeTimers();
    const pending = auth.refreshSession();
    const request = http.expectOne(url('me'));
    await vi.advanceTimersByTimeAsync(10001);
    expect((await pending).status).toBe('unavailable');
    expect(request.cancelled).toBe(true);
    await signIn();
    expect(auth.session().status).toBe('authenticated');
  });

  it('rejects malformed identities and provider navigation URLs', async () => {
    const pending = auth.refreshSession();
    http.expectOne(url('me')).flush({ ...identity, subject: null });
    expect((await pending).status).toBe('unavailable');
    const providers = auth.providers();
    const rejected = expect(providers).rejects.toThrow('Invalid provider response');
    http
      .expectOne(url('providers'))
      .flush([{ id: 'google', loginUrl: 'https://attacker.example' }]);
    await rejected;
    expect(() => auth.signIn({ id: 'google', loginUrl: '//attacker.example' })).toThrow();
    expect(navigate).not.toHaveBeenCalled();
  });

  it.each([
    'https://attacker.example',
    '//attacker.example',
    '/account/../workspaces',
    '/account/%2f%2fattacker.example',
    '/w/product-team/home',
  ])('restricts return target %s to the real account', (target) => {
    auth.signIn({ id: 'google', loginUrl: '/api/auth/login/google' }, target);
    expect(navigate).toHaveBeenCalledWith(url('login/google') + '?returnUrl=%2Faccount%2Fprofile');
    http.expectNone(() => true);
  });

  it('navigates to the provider using the allowed security destination', () => {
    auth.signIn({ id: 'microsoft', loginUrl: '/api/auth/login/microsoft' }, '/account/security');
    expect(navigate).toHaveBeenCalledWith(
      url('login/microsoft') + '?returnUrl=%2Faccount%2Fsecurity',
    );
  });

  it('sends CSRF on logout, waits for 204 and coalesces double clicks', async () => {
    await signIn();
    const first = auth.signOut(),
      second = auth.signOut();
    expect(first).toBe(second);
    const csrf = http.expectOne(url('csrf'));
    expect(csrf.request.withCredentials).toBe(true);
    csrf.flush({ token: 'synthetic-csrf', headerName: 'X-CSRF-Token' });
    await Promise.resolve();
    const logout = http.expectOne(url('logout'));
    expect(logout.request.method).toBe('POST');
    expect(logout.request.withCredentials).toBe(true);
    expect(logout.request.headers.get('X-CSRF-Token')).toBe('synthetic-csrf');
    expect(auth.session().status).toBe('authenticated');
    logout.flush(null, { status: 204, statusText: 'No Content' });
    expect(await first).toBe(true);
    expect(auth.session().status).toBe('anonymous');
    expect(auth.signingOut()).toBe(false);
  });

  it.each([400, 500, 200])('does not report successful logout for status %s', async (status) => {
    await signIn();
    const pending = auth.signOut();
    http.expectOne(url('csrf')).flush({ token: 'token', headerName: 'X-CSRF-Token' });
    await Promise.resolve();
    http.expectOne(url('logout')).flush(null, { status, statusText: 'Test response' });
    expect(await pending).toBe(false);
    expect(auth.session().status).toBe('authenticated');
    expect(auth.logoutError()).toContain('may still be active');
  });

  it.each(['csrf', 'logout'])('handles an expired session at %s', async (step) => {
    await signIn();
    const pending = auth.signOut();
    const csrf = http.expectOne(url('csrf'));
    if (step === 'csrf') csrf.flush(null, { status: 401, statusText: 'Unauthorized' });
    else {
      csrf.flush({ token: 'token', headerName: 'X-CSRF-Token' });
      await Promise.resolve();
      http.expectOne(url('logout')).flush(null, { status: 401, statusText: 'Unauthorized' });
    }
    expect(await pending).toBe(true);
    expect(auth.session().status).toBe('anonymous');
  });

  it('does not resurrect an identity when a pre-logout request arrives late', async () => {
    const checking = auth.refreshSession();
    const late = http.expectOne(url('me'));
    const logout = auth.signOut();
    const duringLogout = auth.refreshSession();
    http.expectNone(url('me'));
    http.expectOne(url('csrf')).flush(null, { status: 401, statusText: 'Unauthorized' });
    await logout;
    late.flush(identity);
    await checking;
    await duringLogout;
    expect(auth.session().status).toBe('anonymous');
  });

  it('makes an interrupted check retryable when logout also fails', async () => {
    const checking = auth.refreshSession();
    const late = http.expectOne(url('me'));
    const logout = auth.signOut();
    http.expectOne(url('csrf')).flush(null, { status: 503, statusText: 'Unavailable' });
    expect(await logout).toBe(false);
    late.flush(identity);
    await checking;
    expect(auth.session().status).toBe('unavailable');
    await signIn();
  });

  it('rejects malformed CSRF before submitting a mutation', async () => {
    const pending = auth.signOut();
    http.expectOne(url('csrf')).flush({ token: 'token', headerName: 'Authorization' });
    expect(await pending).toBe(false);
    http.expectNone(url('logout'));
  });
});
