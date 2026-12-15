import { HttpClient, provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { routes } from '../../app.routes';
import { DIRECTORY_KEY, WorkspaceDirectory } from '../state/workspace-directory';
import { API_ORIGIN, AUTH_NAVIGATE, AuthService } from './auth';
import { sessionExpiryInterceptor } from './session-expiry-interceptor';

const identity = {
  provider: 'google',
  issuer: 'https://accounts.google.com',
  subject: 'synthetic-user',
  name: 'Real identity',
  email: null,
};
const providers = [
  { id: 'microsoft', loginUrl: '/api/auth/login/microsoft' },
  { id: 'google', loginUrl: '/api/auth/login/google' },
];

describe('real authentication and demo routes', () => {
  let http: HttpTestingController;
  let harness: RouterTestingHarness;
  const navigate = vi.fn();
  beforeEach(async () => {
    sessionStorage.clear();
    navigate.mockReset();
    Object.defineProperties(HTMLDialogElement.prototype, {
      showModal: {
        configurable: true,
        value(this: HTMLDialogElement) {
          this.open = true;
        },
      },
      close: {
        configurable: true,
        value(this: HTMLDialogElement) {
          this.open = false;
        },
      },
    });
    vi.stubGlobal('matchMedia', () => ({
      matches: false,
      addEventListener: vi.fn(),
      removeEventListener: vi.fn(),
    }));
    TestBed.configureTestingModule({
      providers: [
        provideRouter(routes),
        provideHttpClient(withInterceptors([sessionExpiryInterceptor])),
        provideHttpClientTesting(),
        { provide: API_ORIGIN, useValue: '' },
        { provide: AUTH_NAVIGATE, useValue: navigate },
      ],
    });
    http = TestBed.inject(HttpTestingController);
    harness = await RouterTestingHarness.create();
  });
  // The production shell's notification bell polls in the background; answer it so request checks stay exact.
  function flushNotifications() {
    for (const request of http.match('/api/notifications'))
      request.flush({ unreadCount: 0, items: [] });
  }
  afterEach(() => {
    flushNotifications();
    http.verify();
    harness.fixture.destroy();
    Reflect.deleteProperty(HTMLDialogElement.prototype, 'showModal');
    Reflect.deleteProperty(HTMLDialogElement.prototype, 'close');
    vi.unstubAllGlobals();
    sessionStorage.clear();
  });

  async function openLogin(path = '/login', options = providers) {
    await harness.navigateByUrl(path);
    http.expectOne('/api/auth/providers').flush(options);
    http.expectOne('/api/auth/me').flush(null, { status: 401, statusText: 'Unauthorized' });
    await vi.waitFor(() => expect(TestBed.inject(AuthService).session().status).toBe('anonymous'));
    await harness.fixture.whenStable();
    harness.detectChanges();
  }
  async function openAccount(path = '/account/profile') {
    const navigation = harness.navigateByUrl(path);
    const request = await vi.waitFor(() => http.expectOne('/api/auth/me'));
    request.flush(identity);
    await navigation;
    harness.detectChanges();
    const workspaces = await vi.waitFor(() => http.expectOne('/api/workspaces?page=0'), {
      timeout: 3500,
    });
    workspaces.flush([]);
    flushNotifications();
    await harness.fixture.whenStable();
    harness.detectChanges();
  }

  it('requires a provider selection and sends the browser to the backend', async () => {
    await openLogin('/login?returnUrl=/account/security');
    const root = harness.routeNativeElement!;
    expect(root.querySelector<HTMLInputElement>('input[type=password]')).toBeNull();
    const button = root.querySelector<HTMLButtonElement>('button[type=submit]')!;
    expect(button.disabled).toBe(true);
    root.querySelector<HTMLInputElement>('input[value=google]')!.click();
    harness.detectChanges();
    expect(button.disabled).toBe(false);
    button.click();
    expect(navigate).toHaveBeenCalledWith('/api/auth/login/google?returnUrl=%2Faccount%2Fsecurity');
  });

  it('selects the sole configured provider', async () => {
    await openLogin('/login', providers.slice(1));
    expect(
      harness.routeNativeElement!.querySelector<HTMLInputElement>('input[type=radio]')!.checked,
    ).toBe(true);
    expect(
      harness.routeNativeElement!.querySelector<HTMLButtonElement>('button[type=submit]')!.disabled,
    ).toBe(false);
  });

  it('shows an honest unavailable state with no providers', async () => {
    await openLogin('/login', []);
    expect(harness.routeNativeElement!.textContent).toContain('Sign-in is temporarily unavailable');
    expect(harness.routeNativeElement!.querySelector('button[type=submit]')).toBeNull();
  });

  it('restores sign-in controls when Back returns a page from the browser cache', async () => {
    await openLogin('/login', providers.slice(1));
    harness.routeNativeElement!.querySelector<HTMLButtonElement>('button[type=submit]')!.click();
    harness.detectChanges();
    expect(
      harness.routeNativeElement!.querySelector<HTMLButtonElement>('button[type=submit]')!.disabled,
    ).toBe(true);
    window.dispatchEvent(new PageTransitionEvent('pageshow', { persisted: true }));
    http.expectOne('/api/auth/providers').flush(providers.slice(1));
    http.expectOne('/api/auth/me').flush(null, { status: 401, statusText: 'Unauthorized' });
    await vi.waitFor(() => expect(TestBed.inject(AuthService).session().status).toBe('anonymous'));
    await harness.fixture.whenStable();
    harness.detectChanges();
    expect(
      harness.routeNativeElement!.querySelector<HTMLButtonElement>('button[type=submit]')!.disabled,
    ).toBe(false);
  });

  it('shows a recoverable provider error and retries without assuming signed out', async () => {
    await harness.navigateByUrl('/login');
    http.expectOne('/api/auth/providers').error(new ProgressEvent('error'));
    http.expectOne('/api/auth/me').flush(null, { status: 503, statusText: 'Unavailable' });
    await vi.waitFor(() =>
      expect(TestBed.inject(AuthService).session().status).toBe('unavailable'),
    );
    await harness.fixture.whenStable();
    harness.detectChanges();
    expect(harness.routeNativeElement!.textContent).toContain('could not check your session');
    const retry = Array.from(harness.routeNativeElement!.querySelectorAll('button')).find(
      (button) => button.textContent?.includes('Try again'),
    )!;
    retry.click();
    http.expectOne('/api/auth/providers').flush(providers);
    await harness.fixture.whenStable();
    harness.detectChanges();
    expect(harness.routeNativeElement!.querySelectorAll('input[type=radio]').length).toBe(2);
  });

  it.each(['/signup', '/signup-ready', '/forgot-password', '/reset-ready'])(
    'redirects legacy form %s to sign-in guidance',
    async (path) => {
      await openLogin(path);
      expect(TestBed.inject(Router).url).toContain('/login?notice=');
      expect(harness.routeNativeElement!.querySelector('input[type=password]')).toBeNull();
      expect(harness.routeNativeElement!.textContent).toContain(
        path.includes('signup') ? 'does not create password accounts' : 'Manage your password',
      );
    },
  );

  it('guards direct account access and preserves only its allowed return destination', async () => {
    const navigation = harness.navigateByUrl('/account/security');
    const request = await vi.waitFor(() => http.expectOne('/api/auth/me'));
    request.flush(null, { status: 401, statusText: 'Unauthorized' });
    await navigation;
    http.expectOne('/api/auth/providers').flush(providers);
    await harness.fixture.whenStable();
    expect(TestBed.inject(Router).url).toBe('/login?returnUrl=%2Faccount%2Fsecurity');
  });

  it('keeps an allowed deep outcome URL when the guard sends an expired session to sign-in', async () => {
    const id = '11111111-2222-3333-4444-555555555555';
    const path = `/app/workspaces/${id}/meetings/${id}/outcomes/${id}?revision=${id}`;
    const navigation = harness.navigateByUrl(path);
    const request = await vi.waitFor(() => http.expectOne('/api/auth/me'));
    request.flush(null, { status: 401, statusText: 'Unauthorized' });
    await navigation;
    http.expectOne('/api/auth/providers').flush(providers);
    await harness.fixture.whenStable();
    expect(
      TestBed.inject(Router).parseUrl(TestBed.inject(Router).url).queryParams['returnUrl'],
    ).toBe(path);
  });

  it('restores identity from the API and keeps sample settings intact across logout', async () => {
    const directory = TestBed.inject(WorkspaceDirectory);
    const sampleProfile = { ...directory.profile() };
    await openAccount();
    const sampleStorage = sessionStorage.getItem(DIRECTORY_KEY);
    expect(sampleStorage).not.toBeNull();
    expect(harness.routeNativeElement!.textContent).toContain('Real identity');
    expect(harness.routeNativeElement!.textContent).toContain('Not provided');
    expect(harness.routeNativeElement!.querySelector('input')).toBeNull();
    const signOut = [...harness.routeNativeElement!.querySelectorAll('dialog button')].find(
      (button) => button.textContent?.trim() === 'Sign out',
    ) as HTMLButtonElement;
    signOut.click();
    http.expectOne('/api/auth/csrf').flush({ token: 'test-csrf', headerName: 'X-CSRF-Token' });
    const logout = await vi.waitFor(() => http.expectOne('/api/auth/logout'));
    logout.flush(null, { status: 204, statusText: 'No Content' });
    const load = await vi.waitFor(() => http.expectOne('/api/auth/providers'));
    load.flush([]);
    await harness.fixture.whenStable();
    expect(TestBed.inject(Router).url).toBe('/login?notice=signed-out');
    expect(directory.profile()).toEqual(sampleProfile);
    expect(sessionStorage.getItem(DIRECTORY_KEY)).toBe(sampleStorage);
    expect(TestBed.inject(AuthService).identity()).toBeNull();
  });

  it('opens the expiry page on focus and preserves the account section on sign-in', async () => {
    await openAccount('/account/security');
    window.dispatchEvent(new Event('focus'));
    http.expectOne('/api/auth/me').flush(null, { status: 401, statusText: 'Unauthorized' });
    const router = TestBed.inject(Router);
    await vi.waitFor(() =>
      expect(router.url).toBe('/session-ended?returnUrl=%2Faccount%2Fsecurity'),
    );
    harness.detectChanges();
    expect(harness.routeNativeElement!.querySelector('h1')?.textContent).toBe(
      'Your session has ended',
    );
    harness.routeNativeElement!.querySelector<HTMLAnchorElement>('main a')!.click();
    const load = await vi.waitFor(() => http.expectOne('/api/auth/providers'));
    load.flush([]);
    await harness.fixture.whenStable();
    expect(router.url).toBe('/login?notice=expired&returnUrl=%2Faccount%2Fsecurity');
    expect(TestBed.inject(AuthService).identity()).toBeNull();
  });

  it('handles expired workspace requests and ignores forbidden requests', async () => {
    await openAccount('/app/workspaces');
    const client = TestBed.inject(HttpClient);
    const apiUrl = '/api/workspaces/example';
    const request = () => client.get(apiUrl, { withCredentials: true }).subscribe({ error() {} });
    request();
    http.expectOne(apiUrl).flush(null, { status: 403, statusText: 'Forbidden' });
    http.expectNone('/api/auth/me');
    expect(TestBed.inject(Router).url).toBe('/app/workspaces');

    request();
    request();
    for (const result of http.match(apiUrl))
      result.flush(null, { status: 401, statusText: 'Unauthorized' });
    http.expectOne('/api/auth/me').flush(null, { status: 401, statusText: 'Unauthorized' });
    await vi.waitFor(() =>
      expect(TestBed.inject(Router).url).toBe('/session-ended?returnUrl=%2Fapp%2Fworkspaces'),
    );
  });

  it('keeps the account page retryable when a focus check cannot reach the API', async () => {
    await openAccount();
    window.dispatchEvent(new Event('focus'));
    http.expectOne('/api/auth/me').error(new ProgressEvent('error'));
    await harness.fixture.whenStable();
    harness.detectChanges();
    expect(TestBed.inject(Router).url).toBe('/app/workspaces?account=profile');
    expect(harness.routeNativeElement!.textContent).toContain('could not verify your session');
    const retry = [...harness.routeNativeElement!.querySelectorAll('dialog button')].find(
      (button) => button.textContent?.trim() === 'Try again',
    ) as HTMLButtonElement;
    retry.click();
    http.expectOne('/api/auth/me').flush(identity);
    await harness.fixture.whenStable();
    harness.detectChanges();
    expect(harness.routeNativeElement!.textContent).toContain('Real identity');
  });

  it('renders fixed callback messages without reflecting arbitrary query text', async () => {
    await openLogin('/login?error=failed&error_description=private-token');
    expect(harness.routeNativeElement!.textContent).toContain('Sign-in could not be completed');
    expect(harness.routeNativeElement!.textContent).not.toContain('private-token');
  });

  it('opens demo workspace and profile settings without any authentication requests', async () => {
    await harness.navigateByUrl('/workspaces');
    await harness.navigateByUrl('/demo/account/profile');
    expect(harness.routeNativeElement!.textContent).toContain('Demo profile settings');
    expect(harness.routeNativeElement!.querySelector('input#profile-name')).not.toBeNull();
    await harness.navigateByUrl('/demo/account/notifications');
    expect(TestBed.inject(Router).url).toBe('/demo/account/notifications');
    http.expectNone(() => true);
  });
});
