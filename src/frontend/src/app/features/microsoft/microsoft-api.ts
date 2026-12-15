import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { firstValueFrom, timeout } from 'rxjs';
import { API_ORIGIN, AUTH_NAVIGATE } from '../../core/auth/auth';
import { CsrfResponse } from '../../core/auth/auth-models';

export const calendarRead = 'Calendars.ReadBasic';
export const calendarWrite = 'Calendars.ReadWrite';
export const draftWrite = 'Mail.ReadWrite';

export interface MicrosoftAccountStatus {
  status: 'disabled' | 'microsoft-sign-in-required' | 'disconnected' | 'reconnect' | 'connected';
  account?: string;
  tenantId?: string;
  scopes?: string[];
  autoCalendar?: boolean;
}

export const hasScope = (account: MicrosoftAccountStatus | null, scope: string) =>
  account?.status === 'connected' &&
  (account.scopes?.includes(scope) ||
    (scope === calendarRead && account.scopes?.includes(calendarWrite)));

const errors: Record<string, string> = {
  MicrosoftPermissionRequired: 'Grant the required Outlook permission in your account panel.',
  MicrosoftReconnectRequired: 'Reconnect your Microsoft account and try again.',
  MicrosoftSignInRequired: 'Sign in with your Microsoft work or school account to continue.',
  MicrosoftTargetChanged: 'The Outlook destination changed. Open a new preview before continuing.',
  MicrosoftPreviewChanged: 'The meeting results changed. Open a new preview before continuing.',
  MicrosoftPreviewExpired: 'This preview expired. Open a new preview before continuing.',
  OutlookEventChanged: 'The Outlook event changed. Refresh your calendar and select it again.',
  MicrosoftItemUnavailable: 'The selected Outlook item is no longer available.',
  NoConfirmedOutcomes: 'Confirm results from the current transcript before exporting.',
  InvalidOutlookTime: 'Choose a valid time zone and an unambiguous start and end within one day.',
  InvalidOutlookDraft: 'Check the draft body and use comma-separated email addresses if needed.',
  InvalidCalendarRange: 'Choose a date range of no more than 31 days.',
  MicrosoftWriteUnknown: 'Microsoft may have saved this item. Check Outlook before trying again.',
  MicrosoftExportForbidden: 'Only workspace owners and managers can export confirmed results.',
};

export function microsoftError(error: unknown): string {
  const code: unknown = error instanceof HttpErrorResponse ? error.error?.code : error;
  if (typeof code === 'string' && Object.hasOwn(errors, code)) return errors[code];
  return error instanceof HttpErrorResponse && error.status === 401
    ? 'Your session ended. Sign in again to continue.'
    : 'We could not complete the Outlook request. Try again or check your account connection.';
}

@Injectable({ providedIn: 'root' })
export class MicrosoftApi {
  private readonly http = inject(HttpClient);
  private readonly origin = inject(API_ORIGIN);
  private readonly navigate = inject(AUTH_NAVIGATE);
  private readonly accountPath = '/api/auth/microsoft-graph';

  read<T>(path: string): Promise<T> {
    return firstValueFrom(
      this.http.get<T>(this.origin + path, { withCredentials: true }).pipe(timeout(45000)),
    );
  }

  account(): Promise<MicrosoftAccountStatus> {
    return this.read(this.accountPath);
  }

  async write<T>(path: string, body: unknown): Promise<T> {
    const csrf = await this.read<CsrfResponse>('/api/auth/csrf');
    if (csrf.headerName !== 'X-CSRF-Token' || !csrf.token) throw new Error('Invalid request token');
    return firstValueFrom(
      this.http
        .post<T>(this.origin + path, body, {
          withCredentials: true,
          headers: { [csrf.headerName]: csrf.token },
        })
        .pipe(timeout(75000)),
    );
  }

  async consent(scope: string): Promise<void> {
    const { url } = await this.write<{ url: string }>(this.accountPath + '/consent', { scope });
    if (!/^\/api\/auth\/microsoft-graph\/authorize\?request=[A-Za-z0-9_%.-]+$/.test(url))
      throw new Error('Invalid Outlook consent URL');
    this.navigate(this.origin + url);
  }

  setCalendarSync(enabled: boolean): Promise<MicrosoftAccountStatus> {
    return this.write(this.accountPath + '/calendar-sync', { enabled });
  }

  disconnect(): Promise<void> {
    return this.write(this.accountPath + '/disconnect', {});
  }
}
