import {
  ChangeDetectionStrategy,
  Component,
  computed,
  inject,
  linkedSignal,
  signal,
} from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { SampleWorkspace } from '../../../../core/state/sample-workspace';
import { Button } from '../../../../shared/ui/button';
import { PageHeader } from '../../../../shared/ui/page-header/page-header';
import { EmptyState } from '../../../../shared/ui/empty-state/empty-state';
import { Tabs } from '../../../../shared/ui/tabs/tabs';
import { Icon } from '../../../../shared/icon/icon';
interface SearchResult {
  id: string;
  type: string;
  title: string;
  description: string;
  path: string;
}
@Component({
  selector: 'app-search-page',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [RouterLink, Button, PageHeader, EmptyState, Tabs, Icon],
  template: `
    <app-page-header
      [eyebrow]="workspace.directory.active().name"
      title="Find the context"
      description="Search meetings, outcomes, and review history in this workspace."
    />
    <form class="search-form" (submit)="search($event)">
      <div class="tt-search">
        <label class="sr-only" for="global-search">Search this workspace</label
        ><app-icon name="search" /><input
          id="global-search"
          class="tt-input"
          type="search"
          placeholder="A meeting, decision, or phrase…"
          [value]="input()"
          (input)="input.set($any($event.target).value)"
        />
      </div>
      <button ttButton type="submit">Search <app-icon name="arrow" /></button>
    </form>
    @if (query()) {
      <div class="results-toolbar">
        <p role="status">
          {{ results().length }} {{ results().length === 1 ? 'result' : 'results' }} for
          <strong>“{{ query() }}”</strong>
        </p>
        <button
          ttButton="quiet"
          type="button"
          [attr.aria-expanded]="filtersOpen()"
          aria-controls="search-filters"
          (click)="filtersOpen.update(toggle)"
        >
          <app-icon name="filter" /> Filter by type
        </button>
      </div>
      @if (filtersOpen()) {
        <div id="search-filters" class="filters">
          <app-tabs
            [options]="types"
            [value]="type()"
            label="Result type"
            (changed)="type.set($event)"
          />
        </div>
      }
      <div class="tt-panel">
        <ul class="tt-list">
          @for (item of results(); track item.id) {
            <li class="tt-row">
              <span class="result-icon"
                ><app-icon
                  [name]="
                    item.type === 'meetings'
                      ? 'meeting'
                      : item.type === 'history'
                        ? 'clock'
                        : 'checkCircle'
                  "
              /></span>
              <div class="tt-row-main">
                <div class="result-type">{{ item.type }}</div>
                <h2>
                  <a [routerLink]="item.path">{{ item.title }}</a>
                </h2>
                <p>{{ item.description }}</p>
              </div>
              <a ttButton="quiet" [routerLink]="item.path" [attr.aria-label]="'Open ' + item.title"
                ><app-icon name="arrow"
              /></a>
            </li>
          }
        </ul>
        @if (!results().length) {
          <app-empty-state
            title="No matching results"
            description="Try a shorter phrase or choose a different content type."
            icon="search"
          />
        }
      </div>
    } @else {
      <div class="tt-panel">
        <app-empty-state
          title="Every outcome has a starting point"
          description="Enter a name or phrase to find its meeting, reviewed outcome, or history."
          icon="search"
        />
      </div>
    }
  `,
  styles: `
    .search-form {
      display: flex;
      gap: 12px;
      margin-bottom: 28px;
    }
    .search-form .tt-search {
      flex: 1;
      width: auto;
    }
    .results-toolbar {
      display: flex;
      align-items: center;
      justify-content: space-between;
      gap: 16px;
      margin-bottom: 18px;
    }
    .results-toolbar p {
      color: var(--body);
      font-size: 13px;
      overflow-wrap: anywhere;
    }
    .filters {
      margin-bottom: 20px;
    }
    .result-icon {
      color: var(--muted);
    }
    .result-type {
      margin-bottom: 6px;
      font-size: 10px;
      text-transform: uppercase;
      color: var(--muted);
      letter-spacing: 0.1em;
    }
    @media (max-width: 600px) {
      .search-form,
      .results-toolbar {
        flex-wrap: wrap;
      }
      .search-form .tt-search {
        flex-basis: 100%;
      }
      .search-form .tt-button {
        width: 100%;
      }
    }
  `,
})
export class SearchPage {
  protected readonly workspace = inject(SampleWorkspace);
  private readonly router = inject(Router);
  private readonly route = inject(ActivatedRoute);
  private readonly params = toSignal(this.route.queryParamMap, {
    initialValue: this.route.snapshot.queryParamMap,
  });
  protected readonly query = computed(() => (this.params().get('q') ?? '').trim());
  protected readonly input = linkedSignal(() => this.query());
  protected readonly type = signal('all');
  protected readonly filtersOpen = signal(false);
  protected readonly toggle = (value: boolean) => !value;
  protected readonly types = [
    { value: 'all', label: 'Everything' },
    { value: 'meetings', label: 'Meetings' },
    { value: 'outcomes', label: 'Outcomes' },
    { value: 'history', label: 'History' },
  ];
  protected readonly results = computed(() => {
    const query = this.query().toLowerCase();
    if (!query) return [];
    const items: SearchResult[] = [
      ...this.workspace
        .meetings()
        .map((meeting) => ({
          id: 'meeting-' + meeting.id,
          type: 'meetings',
          title: meeting.title,
          description: meeting.summary,
          path: this.workspace.path('/meetings/' + meeting.id),
        })),
      ...this.workspace
        .meetings()
        .flatMap((meeting) =>
          this.workspace
            .outcomes(meeting)
            .map((outcome) => ({
              id: 'outcome-' + meeting.id + '-' + outcome.id,
              type: 'outcomes',
              title: outcome.title,
              description: outcome.status + ' · ' + meeting.title,
              path: this.workspace.path('/review/' + meeting.id + '/' + outcome.id),
            })),
        ),
      ...this.workspace
        .records()
        .filter((record) => !record.meetingId || !this.workspace.meeting(record.meetingId))
        .map((record) => ({
          id: 'record-' + record.id,
          type: 'outcomes',
          title: record.title,
          description: 'confirmed · ' + record.meeting,
          path: this.workspace.path('/confirmed'),
        })),
      ...this.workspace
        .auditEvents()
        .map((event) => ({
          id: 'event-' + event.id,
          type: 'history',
          title: event.title,
          description: event.description,
          path: this.workspace.path('/history/' + event.id),
        })),
    ];
    return items.filter(
      (item) =>
        (this.type() === 'all' || item.type === this.type()) &&
        (item.title + ' ' + item.description).toLowerCase().includes(query),
    );
  });
  protected search(event: Event): void {
    event.preventDefault();
    void this.router.navigate([], {
      relativeTo: this.route,
      queryParams: { q: this.input().trim() || null },
    });
  }
}
