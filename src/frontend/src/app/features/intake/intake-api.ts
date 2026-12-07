import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { firstValueFrom, timeout } from 'rxjs';
import { API_ORIGIN } from '../../core/auth/auth';
import { CsrfResponse } from '../../core/auth/auth-models';
export type { WorkspaceRecord } from '../../core/state/workspace-session';
export interface MeetingRecord {
  id: string;
  title: string;
  version: number;
  archivedAt: string | null;
  heldAt: string | null;
  timeZone: string;
  teamsJoinUrl?: string | null;
}
export interface MeetingListItem extends MeetingRecord {
  createdAt: string;
  hasTranscript: boolean;
}
export interface RevisionRecord {
  id: string;
  revisionNo: number;
  createdAt: string;
  changeReason: string | null;
  sourceSha256: string;
  rawSource?: string;
}
export interface CueRecord {
  id: string;
  sequenceNo: number;
  speakerLabel: string | null;
  startMs: number;
  endMs: number;
  content: string;
}
export interface RevisionContent {
  revision: RevisionRecord;
  segments: CueRecord[];
}
@Injectable({ providedIn: 'root' })
export class IntakeApi {
  private readonly http = inject(HttpClient);
  private readonly origin = inject(API_ORIGIN);
  read<T>(path: string): Promise<T> {
    return firstValueFrom(
      this.http
        .get<T>(`${this.origin}/api/workspaces${path}`, { withCredentials: true })
        .pipe(timeout(15000)),
    );
  }
  async write<T>(path: string, body: unknown): Promise<T> {
    const csrf = await firstValueFrom(
      this.http
        .get<CsrfResponse>(`${this.origin}/api/auth/csrf`, { withCredentials: true })
        .pipe(timeout(15000)),
    );
    if (csrf.headerName !== 'X-CSRF-Token' || !csrf.token)
      throw new Error('Could not prepare request.');
    return firstValueFrom(
      this.http
        .post<T>(`${this.origin}/api/workspaces${path}`, body, {
          withCredentials: true,
          headers: { [csrf.headerName]: csrf.token },
        })
        .pipe(timeout(20000)),
    );
  }
}

export function intakeError(error: unknown): string {
  if (error instanceof HttpErrorResponse) {
    if (error.status === 401) return 'Your session ended. Sign in again to continue.';
    if (error.status === 403) return 'Your workspace role does not permit this action.';
    if (error.status === 404) return 'This record is unavailable in this workspace.';
    if (error.status === 409)
      return 'This record changed. Review the latest version before trying again.';
    if (error.status === 413) return 'Choose a VTT file of at most 2 MiB.';
    if (error.status === 422)
      return 'Check the meeting details or choose a valid UTF-8 WebVTT file.';
  }
  return 'We could not complete the request. Check your connection and try again.';
}
