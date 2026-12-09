import { HttpClient, HttpErrorResponse, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable, EMPTY, defer, expand, switchMap, throwError, timeout, timer } from 'rxjs';
import { API_ORIGIN } from '../../core/auth/auth';
import { CsrfResponse } from '../../core/auth/auth-models';
import { Run, RunRequest } from './review-models';

@Injectable({ providedIn: 'root' })
export class ReviewApi {
  private readonly http = inject(HttpClient);
  private readonly origin = inject(API_ORIGIN);
  get<T>(path: string, query: object = {}): Observable<T> {
    let params = new HttpParams();
    for (const [key, value] of Object.entries(query))
      if (value !== undefined && value !== null && value !== '')
        params = params.set(key, String(value));
    return this.http
      .get<T>(`${this.origin}/api/workspaces${path}`, { withCredentials: true, params })
      .pipe(timeout(20000));
  }
  post<T>(path: string, body: unknown): Observable<T> {
    return this.mutate<T>('POST', path, body);
  }
  patch<T>(path: string, body: unknown): Observable<T> {
    return this.mutate<T>('PATCH', path, body);
  }
  private mutate<T>(method: 'POST' | 'PATCH', path: string, body: unknown): Observable<T> {
    return this.http
      .get<CsrfResponse>(`${this.origin}/api/auth/csrf`, { withCredentials: true })
      .pipe(
        timeout(10000),
        switchMap((csrf) => {
          if (csrf.headerName !== 'X-CSRF-Token' || typeof csrf.token !== 'string' || !csrf.token)
            return throwError(() => new Error('Invalid CSRF response'));
          return this.http
            .request<T>(method, `${this.origin}/api/workspaces${path}`, {
              body,
              withCredentials: true,
              headers: { [csrf.headerName]: csrf.token },
            })
            .pipe(timeout(20000));
        }),
      );
  }
}
export function pollRun(read: () => Observable<Run>, delay = 1000): Observable<Run> {
  return defer(read).pipe(
    expand((run, attempt) =>
      run.status === 'Succeeded' || run.status === 'Failed'
        ? EMPTY
        : timer(Math.min(10000, delay * 2 ** attempt)).pipe(switchMap(read)),
    ),
  );
}
// A network retry reuses this immutable request, including the originally viewed source/version.
export class PendingAnalysis {
  private request: RunRequest | null = null;
  begin(source: string, version: number): RunRequest {
    return (this.request ??= {
      transcriptRevisionId: source,
      expectedMeetingVersion: version,
      requestKey: crypto.randomUUID(),
    });
  }
  get current() {
    return this.request;
  }
  clear() {
    this.request = null;
  }
}
export function reviewError(error: unknown): string {
  if (error instanceof HttpErrorResponse) {
    const code = typeof error.error?.code === 'string' ? error.error.code : '';
    if (error.status === 503 && ['DestinationUnavailable', 'CredentialsUnavailable'].includes(code))
      return 'Jira is unavailable for this workspace. Ask your workspace owner to check the connection.';
    if (error.status === 409 && code === 'JiraProjectAlreadyConnected')
      return 'This workspace already has a Jira project. Manage the current project in Jira settings.';
    if (code === 'JiraReconnectRequired')
      return 'Ask a workspace owner to disconnect and reconnect this project in Jira settings.';
    if (error.status === 409 && code === 'ConnectionDisabled')
      return 'This Jira project was disconnected. Refresh the delivery status before trying again.';
    if (error.status === 409 && code === 'PreviewChanged')
      return 'The Jira payload or assignment changed. Cancel this preview and inspect a new preview before sending.';
    if (error.status === 409 && code === 'HandoffNotRetryable')
      return 'This delivery cannot be retried. Refresh its status; Unknown deliveries require reconciliation.';
    if (error.status === 401) return 'Your session ended. Sign in again to continue.';
    if (error.status === 403)
      return 'Your workspace permissions changed. Refresh access before continuing.';
    if (error.status === 404) return 'This record is unavailable in this workspace.';
    if (error.status === 409 && code === 'DecisionAlreadySuperseded')
      return 'This decision already has a confirmed replacement. Review the ledger before choosing a target.';
    if (error.status === 409 && code === 'DecisionTargetChanged')
      return 'The selected decision changed. Reload the record and review the target again.';
    if (error.status === 409)
      return 'This record or source changed. Review the current record before submitting again.';
    if (error.status === 503)
      return code === 'ConfigurationUnavailable'
        ? 'Analysis is temporarily unavailable. You can still review existing results.'
        : 'A required service is unavailable. Please retry.';
    if (error.status === 422)
      return (
        (
          {
            TaskOwnerRequired: 'Assign an active workspace member before confirming.',
            OwnerUnavailable: 'The assigned member is no longer available.',
            InvalidDecisionTarget: 'Choose an effective confirmed decision from this workspace.',
            InvalidEvidence: 'Choose Content evidence from this exact source revision.',
            ReasonRequired: 'Provide a reason of at most 1000 characters.',
            AssigneeMappingRequired:
              'A verified Jira assignee mapping or explicit unassigned policy is required.',
            DestinationTitleTooLong:
              'This title exceeds the Jira limit. Create and review a separate corrected proposal.',
          } as Record<string, string>
        )[code] ?? 'Check the fields, evidence, and current workspace members.'
      );
    if (error.status === 400)
      return 'The request could not be validated. Refresh and check your input.';
  }
  return 'The request could not be confirmed. Reload the stored record before deciding whether to retry.';
}
export const part = (value: string) => encodeURIComponent(value);
