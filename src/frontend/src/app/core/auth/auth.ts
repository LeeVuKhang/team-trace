import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { Injectable, InjectionToken, computed, inject, signal } from '@angular/core';
import { firstValueFrom, timeout } from 'rxjs';
import { environment } from '../../../environments/environment';
import {
  AuthProvider,
  AuthSession,
  CsrfResponse,
  ExternalIdentity,
  accountReturnUrl,
} from './auth-models';

export const API_ORIGIN = new InjectionToken<string>('API_ORIGIN', {
  providedIn: 'root',
  factory: () => environment.apiOrigin,
});
export const AUTH_NAVIGATE = new InjectionToken<(url: string) => void>('AUTH_NAVIGATE', {
  providedIn: 'root',
  factory: () => (url) => window.location.assign(url),
});

@Injectable({ providedIn: 'root' })
export class AuthService {
  private readonly http = inject(HttpClient);
  private readonly origin = inject(API_ORIGIN);
  private readonly navigate = inject(AUTH_NAVIGATE);
  private readonly sessionState = signal<AuthSession>({ status: 'unknown' });
  readonly session = this.sessionState.asReadonly();
  readonly identity = computed(() => {
    const session = this.session();
    return session.status === 'authenticated' ? session.identity : null;
  });
  readonly signingOut = signal(false);
  readonly logoutError = signal('');
  private pendingSession?: Promise<AuthSession>;
  private pendingLogout?: Promise<boolean>;
  private revision = 0;
  private hadSession = false;

  async providers(): Promise<AuthProvider[]> {
    const result = await firstValueFrom(
      this.http
        .get<AuthProvider[]>(this.url('/providers'), { withCredentials: true })
        .pipe(timeout(10000)),
    );
    if (
      !Array.isArray(result) ||
      result.some(
        (item) =>
          !item ||
          !['microsoft', 'google'].includes(item.id) ||
          item.loginUrl !== `/api/auth/login/${item.id}`,
      ) ||
      new Set(result.map((item) => item.id)).size !== result.length
    ) {
      throw new Error('Invalid provider response');
    }
    return result;
  }

  refreshSession({ background = false } = {}): Promise<AuthSession> {
    if (this.pendingLogout) return this.pendingLogout.then(() => this.session());
    if (this.pendingSession) return this.pendingSession;
    const revision = this.revision;
    if (!background) this.sessionState.set({ status: 'checking' });
    const request = this.readSession().then((session) => {
      if (revision === this.revision) {
        if (background && session.status === 'unavailable') return this.session();
        if (session.status === 'authenticated') this.hadSession = true;
        this.sessionState.set(
          session.status === 'anonymous' && this.hadSession ? { status: 'expired' } : session,
        );
      }
      return this.session();
    });
    this.pendingSession = request;
    void request.finally(() => {
      if (this.pendingSession === request) this.pendingSession = undefined;
    });
    return request;
  }

  signIn(provider: AuthProvider, returnUrl?: string | null): void {
    if (
      !['microsoft', 'google'].includes(provider.id) ||
      provider.loginUrl !== `/api/auth/login/${provider.id}`
    )
      throw new Error('Invalid provider');
    this.navigate(
      `${this.origin}${provider.loginUrl}?returnUrl=${encodeURIComponent(accountReturnUrl(returnUrl))}`,
    );
  }

  signOut(): Promise<boolean> {
    if (this.pendingLogout) return this.pendingLogout;
    this.revision++;
    this.pendingSession = undefined;
    this.signingOut.set(true);
    this.logoutError.set('');
    const request = this.endSession();
    this.pendingLogout = request;
    void request.finally(() => {
      this.pendingLogout = undefined;
      this.signingOut.set(false);
    });
    return request;
  }

  private async readSession(): Promise<AuthSession> {
    try {
      const identity = await firstValueFrom(
        this.http
          .get<ExternalIdentity>(this.url('/me'), { withCredentials: true })
          .pipe(timeout(10000)),
      );
      if (
        !identity ||
        !['microsoft', 'google'].includes(identity.provider) ||
        typeof identity.issuer !== 'string' ||
        !identity.issuer ||
        typeof identity.subject !== 'string' ||
        !identity.subject ||
        (identity.name != null && typeof identity.name !== 'string') ||
        (identity.email != null && typeof identity.email !== 'string')
      ) {
        return { status: 'unavailable' };
      }
      return { status: 'authenticated', identity };
    } catch (error) {
      return {
        status:
          error instanceof HttpErrorResponse && error.status === 401 ? 'anonymous' : 'unavailable',
      };
    }
  }

  private async endSession(): Promise<boolean> {
    try {
      const csrf = await firstValueFrom(
        this.http
          .get<CsrfResponse>(this.url('/csrf'), { withCredentials: true })
          .pipe(timeout(10000)),
      );
      if (
        !csrf ||
        csrf.headerName !== 'X-CSRF-Token' ||
        typeof csrf.token !== 'string' ||
        !csrf.token
      ) {
        throw new Error('Invalid CSRF response');
      }
      const response = await firstValueFrom(
        this.http
          .post(this.url('/logout'), null, {
            withCredentials: true,
            observe: 'response',
            headers: { [csrf.headerName]: csrf.token },
          })
          .pipe(timeout(10000)),
      );
      if (response.status !== 204) throw new Error('Unexpected logout response');
    } catch (error) {
      if (!(error instanceof HttpErrorResponse && error.status === 401)) {
        if (this.session().status === 'checking') this.sessionState.set({ status: 'unavailable' });
        this.logoutError.set(
          'Could not sign out. Your session may still be active. Please try again.',
        );
        return false;
      }
    }
    this.hadSession = false;
    this.sessionState.set({ status: 'anonymous' });
    return true;
  }

  private url(path: string): string {
    return `${this.origin}/api/auth${path}`;
  }
}
