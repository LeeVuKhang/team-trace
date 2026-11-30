import { HttpClient } from '@angular/common/http';
import { DestroyRef, Injectable, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { Subscription, forkJoin, timeout } from 'rxjs';
import { API_ORIGIN } from '../auth/auth';

export interface WorkspaceRecord {
  id: string;
  name: string;
  archivedAt: string | null;
}

export interface WorkspaceAccess {
  role: string;
  canWrite: boolean;
  canReview: boolean;
  archivedAt: string | null;
}

@Injectable()
export class WorkspaceSession {
  private readonly http = inject(HttpClient);
  private readonly destroy = inject(DestroyRef);
  private readonly origin = inject(API_ORIGIN);
  private request?: Subscription;
  readonly id = signal('');
  readonly meetingSearch = signal('');
  readonly meetingState = signal('active');
  readonly meetingPage = signal(0);
  readonly workspace = signal<WorkspaceRecord | null>(null);
  readonly access = signal<WorkspaceAccess | null>(null);
  readonly loading = signal(true);
  readonly error = signal('');
  readonly path = computed(() => '/' + encodeURIComponent(this.id()));
  readonly route = computed(() => '/app/workspaces/' + encodeURIComponent(this.id()));

  open(id: string): void {
    this.request?.unsubscribe();
    if (this.id() !== id) {
      this.meetingSearch.set('');
      this.meetingState.set('active');
      this.meetingPage.set(0);
    }
    this.id.set(id);
    this.workspace.set(null);
    this.access.set(null);
    this.loading.set(true);
    this.error.set('');
    const url = this.origin + '/api/workspaces' + this.path();
    const options = { withCredentials: true };
    this.request = forkJoin({
      workspace: this.http.get<WorkspaceRecord>(url, options),
      access: this.http.get<WorkspaceAccess>(url + '/review-access', options),
    })
      .pipe(timeout(15000), takeUntilDestroyed(this.destroy))
      .subscribe({
        next: ({ workspace, access }) => {
          this.workspace.set(workspace);
          this.access.set(access);
          this.loading.set(false);
        },
        error: (error) => {
          this.loading.set(false);
          this.error.set(
            error.status === 401
              ? 'Your session ended. Sign in again to continue.'
              : [403, 404].includes(error.status)
                ? 'This workspace is unavailable to your account.'
                : 'We could not load this workspace. Try again.',
          );
        },
      });
  }

  retry(): void {
    this.open(this.id());
  }
}
