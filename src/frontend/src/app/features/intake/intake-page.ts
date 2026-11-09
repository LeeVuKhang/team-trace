import { Component, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { HttpErrorResponse } from '@angular/common/http';
import {
  IntakeApi,
  WorkspaceRecord,
  MeetingRecord,
  RevisionRecord,
  RevisionContent,
} from './intake-api';

@Component({
  selector: 'app-intake-page',
  imports: [FormsModule, RouterLink],
  template: ` <main id="main" tabindex="-1">
    <a routerLink="/account/profile">Account</a>
    <h1>Workspace transcripts</h1>
    @if (error()) {
      <p role="alert">{{ error() }}</p>
    }
    @if (busy()) {
      <p role="status">Loading…</p>
    }
    <button (click)="load()" [disabled]="busy()">Refresh workspaces</button>
    @if (!busy() && !workspaces().length) {
      <p>No workspace access yet. Ask the workspace owner to add your account.</p>
    }
    <nav aria-label="Workspaces">
      @for (w of workspaces(); track w.id) {
        <button (click)="open(w)" [disabled]="busy()">{{ w.name }}</button>
      }
    </nav>
    @if (workspace(); as w) {
      <h2>{{ w.name }}</h2>
      <a [routerLink]="['/app/workspaces', w.id, 'decisions']">Decision Ledger</a>
      <form (ngSubmit)="create()">
        <label
          >Meeting title <input name="title" [(ngModel)]="title" required maxlength="300"
        /></label>
        <label
          >Meeting date and time (your browser time zone, optional)
          <input type="datetime-local" name="heldAt" [(ngModel)]="heldAt"
        /></label>
        <label>Time zone <input name="zone" [(ngModel)]="zone" required /></label
        ><button [disabled]="busy() || !title.trim()">Create meeting</button>
      </form>
      <ul>
        @for (m of meetings(); track m.id) {
          <li>
            <button (click)="select(m)" [disabled]="busy()">
              {{ m.title }} {{ m.archivedAt ? '(archived)' : '' }}
            </button>
          </li>
        }
      </ul>
      <button (click)="meetingPage(1)" [disabled]="busy() || meetings().length < 50">
        Next meetings</button
      ><button (click)="meetingPage(-1)" [disabled]="busy() || page === 0">
        Previous meetings
      </button>
      <button (click)="history()" [disabled]="busy()">Workspace history</button>
      @for (event of events(); track event.id) {
        <p>{{ event.occurredAt }} — {{ event.action }}</p>
      }
    }
    @if (meeting(); as m) {
      <h2>{{ m.title }}</h2>
      <p>
        <a [routerLink]="['/app/workspaces', workspace()!.id, 'meetings', m.id]"
          >Open analysis and review</a
        >
      </p>
      @if (!m.archivedAt) {
        <form (ngSubmit)="upload()">
          <label
            >VTT file (maximum 2 MiB) <input type="file" accept=".vtt" (change)="choose($event)"
          /></label>
          <label
            >Reason for changing the source
            <input name="reason" [(ngModel)]="reason" maxlength="1000"
          /></label>
          <button [disabled]="busy() || !file">Save transcript revision</button>
        </form>
        <button (click)="archive()" [disabled]="busy()">Archive meeting</button>
      }
      <nav aria-label="Transcript revisions">
        @for (r of revisions(); track r.id) {
          <button (click)="readRevision(r.id)" [disabled]="busy()">
            Revision {{ r.revisionNo }}
          </button>
        }
      </nav>
      <button (click)="revisionPage(1)" [disabled]="busy() || revisions().length < 50">
        Older revisions</button
      ><button (click)="revisionPage(-1)" [disabled]="busy() || revisionIndex === 0">
        Newer revisions
      </button>
      @if (content(); as c) {
        <h3>Revision {{ c.revision.revisionNo }}</h3>
        <p>SHA-256: {{ c.revision.sourceSha256 }}</p>
        @for (cue of c.segments; track cue.id) {
          <article>
            <p>
              {{ cue.startMs / 1000 }}–{{ cue.endMs / 1000 }}s ·
              {{ cue.speakerLabel || 'Unknown speaker' }}
            </p>
            <p class="cue">{{ cue.content }}</p>
          </article>
        }
        <button (click)="segmentPage(1)" [disabled]="busy() || c.segments.length < 200">
          Next segments</button
        ><button (click)="segmentPage(-1)" [disabled]="busy() || segmentIndex === 0">
          Previous segments
        </button>
        <details>
          <summary>Original VTT</summary>
          <pre>{{ c.revision.rawSource }}</pre>
        </details>
      }
    }
  </main>`,
  styles: [
    `
      main {
        box-sizing: border-box;
        width: 100%;
        overflow-wrap: anywhere;
        max-width: 60rem;
        margin: 2rem auto;
        padding: 1rem;
      }
      form {
        display: grid;
        gap: 1rem;
        margin: 1rem 0;
      }
      label {
        display: grid;
        gap: 0.5rem;
      }
      button,
      input {
        padding: 0.6rem;
        margin: 0.2rem;
      }
      input {
        min-width: 0;
        max-width: 100%;
        width: 100%;
        box-sizing: border-box;
        margin: 0;
      }
      pre {
        max-width: 100%;
        overflow: auto;
      }
      .cue {
        white-space: pre-wrap;
      }
      article {
        border-bottom: 1px solid #aaa;
      }
    `,
  ],
})
export class IntakePage {
  private readonly api = inject(IntakeApi);
  readonly workspaces = signal<WorkspaceRecord[]>([]);
  readonly workspace = signal<WorkspaceRecord | null>(null);
  readonly meetings = signal<MeetingRecord[]>([]);
  readonly meeting = signal<MeetingRecord | null>(null);
  readonly revisions = signal<RevisionRecord[]>([]);
  readonly content = signal<RevisionContent | null>(null);
  readonly events = signal<{ id: string; action: string; occurredAt: string }[]>([]);
  readonly busy = signal(false);
  readonly error = signal('');
  title = '';
  heldAt = '';
  zone = Intl.DateTimeFormat().resolvedOptions().timeZone;
  reason = '';
  file?: File;
  page = 0;
  revisionIndex = 0;
  segmentIndex = 0;
  constructor() {
    void this.load();
  }
  private async run(action: () => Promise<void>): Promise<void> {
    if (this.busy()) return;
    this.busy.set(true);
    this.error.set('');
    try {
      await action();
    } catch (e) {
      this.error.set(
        e instanceof HttpErrorResponse
          ? e.status === 409
            ? 'This record changed. Reopen the meeting and review the latest version before retrying.'
            : e.status === 403
              ? 'Your workspace role does not permit this action.'
              : e.status === 401
                ? 'Sign in again to continue.'
                : e.error?.title || 'The service is unavailable. Please retry.'
          : 'Could not complete the request.',
      );
    } finally {
      this.busy.set(false);
    }
  }
  load() {
    return this.run(async () => {
      this.workspace.set(null);
      this.meeting.set(null);
      this.content.set(null);
      this.workspaces.set(await this.api.read<WorkspaceRecord[]>(''));
    });
  }
  open(w: WorkspaceRecord) {
    return this.run(async () => {
      this.workspace.set(w);
      this.meeting.set(null);
      this.content.set(null);
      this.events.set([]);
      this.page = 0;
      this.meetings.set(await this.api.read<MeetingRecord[]>(`/${w.id}/meetings`));
    });
  }
  meetingPage(delta: number) {
    return this.run(async () => {
      this.page = Math.max(0, this.page + delta);
      this.meetings.set(
        await this.api.read<MeetingRecord[]>(`/${this.workspace()!.id}/meetings?page=${this.page}`),
      );
    });
  }
  create() {
    return this.run(async () => {
      const w = this.workspace()!;
      const m = await this.api.write<MeetingRecord>(`/${w.id}/meetings`, {
        title: this.title,
        heldAt: this.heldAt ? new Date(this.heldAt).toISOString() : null,
        timeZone: this.zone,
      });
      this.title = '';
      this.meetings.update((rows) => [m, ...rows]);
      await this.refresh(m.id);
    });
  }
  select(m: MeetingRecord) {
    return this.run(() => this.refresh(m.id));
  }
  private async refresh(id: string) {
    const path = `/${this.workspace()!.id}/meetings/${id}`;
    this.meeting.set(await this.api.read<MeetingRecord>(path));
    this.content.set(null);
    this.revisionIndex = 0;
    this.revisions.set(await this.api.read<RevisionRecord[]>(`${path}/transcript-revisions`));
  }
  choose(event: Event) {
    this.file = (event.target as HTMLInputElement).files?.[0];
  }
  upload() {
    return this.run(async () => {
      if (
        !this.file ||
        this.file.size > 2 * 1024 * 1024 ||
        !this.file.name.toLowerCase().endsWith('.vtt')
      ) {
        this.error.set('Choose a VTT file of at most 2 MiB.');
        return;
      }
      const m = this.meeting()!;
      const form = new FormData();
      form.append('file', this.file);
      form.append('expectedVersion', String(m.version));
      form.append('reason', this.reason);
      await this.api.write(`/${this.workspace()!.id}/meetings/${m.id}/transcript-revisions`, form);
      this.reason = '';
      await this.refresh(m.id);
    });
  }
  archive() {
    return this.run(async () => {
      const m = this.meeting()!;
      await this.api.write(`/${this.workspace()!.id}/meetings/${m.id}/archive`, {
        expectedVersion: m.version,
      });
      await this.refresh(m.id);
      this.meetings.update((rows) => rows.map((row) => (row.id === m.id ? this.meeting()! : row)));
    });
  }
  revisionPage(delta: number) {
    return this.run(async () => {
      this.revisionIndex = Math.max(0, this.revisionIndex + delta);
      this.revisions.set(
        await this.api.read<RevisionRecord[]>(
          `/${this.workspace()!.id}/meetings/${this.meeting()!.id}/transcript-revisions?page=${this.revisionIndex}`,
        ),
      );
    });
  }
  readRevision(id: string) {
    return this.run(async () => {
      this.segmentIndex = 0;
      await this.fetchContent(id);
    });
  }
  segmentPage(delta: number) {
    return this.run(async () => {
      this.segmentIndex = Math.max(0, this.segmentIndex + delta);
      await this.fetchContent(this.content()!.revision.id);
    });
  }
  private async fetchContent(id: string) {
    this.content.set(
      await this.api.read<RevisionContent>(
        `/${this.workspace()!.id}/meetings/${this.meeting()!.id}/transcript-revisions/${id}?page=${this.segmentIndex}`,
      ),
    );
  }
  history() {
    return this.run(async () => {
      this.events.set(
        await this.api.read<{ id: string; action: string; occurredAt: string }[]>(
          `/${this.workspace()!.id}/activity`,
        ),
      );
    });
  }
}
