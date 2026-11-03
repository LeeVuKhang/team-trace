import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { API_ORIGIN } from '../../core/auth/auth';
import { CsrfResponse } from '../../core/auth/auth-models';
export interface WorkspaceRecord {
  id: string;
  name: string;
}
export interface MeetingRecord {
  id: string;
  title: string;
  version: number;
  archivedAt: string | null;
}
export interface RevisionRecord {
  id: string;
  revisionNo: number;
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
      this.http.get<T>(`${this.origin}/api/workspaces${path}`, { withCredentials: true }),
    );
  }
  async write<T>(path: string, body: unknown): Promise<T> {
    const csrf = await firstValueFrom(
      this.http.get<CsrfResponse>(`${this.origin}/api/auth/csrf`, { withCredentials: true }),
    );
    if (csrf.headerName !== 'X-CSRF-Token' || !csrf.token)
      throw new Error('Could not prepare request.');
    return firstValueFrom(
      this.http.post<T>(`${this.origin}/api/workspaces${path}`, body, {
        withCredentials: true,
        headers: { [csrf.headerName]: csrf.token },
      }),
    );
  }
}
