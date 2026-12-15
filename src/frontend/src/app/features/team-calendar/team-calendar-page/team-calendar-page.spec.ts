import { TestBed } from '@angular/core/testing';
import { ActivatedRoute, convertToParamMap, provideRouter } from '@angular/router';
import { BehaviorSubject, of } from 'rxjs';
import { WorkspaceSession } from '../../../core/state/workspace-session';
import { ReviewApi } from '../../persisted-review/review-api';
import { TeamCalendar, TeamCalendarPage, dayKey, outlookLabel } from './team-calendar-page';

describe('TeamCalendarPage', () => {
  afterEach(() => TestBed.resetTestingModule());

  async function render(calendar: Partial<TeamCalendar>) {
    const now = new Date();
    const day = (offset: number) =>
      dayKey(new Date(now.getFullYear(), now.getMonth(), 15 + offset));
    const api = {
      get: vi.fn(() =>
        of({
          from: day(-30),
          to: day(30),
          outlookAutoSync: false,
          items: [
            {
              kind: 'meeting',
              id: 'm1',
              meetingId: 'm1',
              title: 'Sprint planning',
              meetingTitle: 'Sprint planning',
              startsAt: new Date(now.getFullYear(), now.getMonth(), 15, 9).toISOString(),
              dueDate: null,
              timeZone: 'UTC',
              ownerName: null,
              assignedToMe: false,
              teamsJoinUrl: 'https://teams.microsoft.com/l/meetup-join/fixture',
              outlookStatus: 'synced',
              outlookLink: 'https://outlook.office.com/calendar/item/fixture',
            },
            {
              kind: 'task',
              id: 't1',
              meetingId: 'm1',
              title: 'Publish release notes',
              meetingTitle: 'Sprint planning',
              startsAt: null,
              dueDate: day(1),
              timeZone: 'UTC',
              ownerName: 'Teammate',
              assignedToMe: false,
              teamsJoinUrl: null,
              outlookStatus: null,
              outlookLink: null,
            },
          ],
          ...calendar,
        }),
      ),
    };
    TestBed.configureTestingModule({
      imports: [TeamCalendarPage],
      providers: [
        provideRouter([]),
        { provide: ReviewApi, useValue: api },
        {
          provide: ActivatedRoute,
          useValue: { parent: { paramMap: new BehaviorSubject(convertToParamMap({})) } },
        },
        {
          provide: WorkspaceSession,
          useValue: {
            path: () => '/workspace',
            route: () => '/app/workspaces/workspace',
            workspace: () => ({ name: 'Test workspace' }),
          },
        },
      ],
    });
    const fixture = TestBed.createComponent(TeamCalendarPage);
    fixture.detectChanges();
    await fixture.whenStable();
    return { fixture, api, page: fixture.nativeElement as HTMLElement };
  }

  it('shows meetings and confirmed tasks with their Outlook status', async () => {
    const { api, page } = await render({});
    const [path, query] = api.get.mock.calls[0] as unknown as [
      string,
      { from: string; to: string },
    ];
    expect(path).toBe('/workspace/team-calendar');
    expect(query.from <= query.to).toBe(true);
    const text = page.textContent ?? '';
    expect(text).toContain('Sprint planning');
    expect(text).toContain('Publish release notes');
    expect(text).toContain('Teammate');
    expect(text).toContain('In Outlook');
    expect(text).toContain('automatic Outlook calendar');
    const link = page.querySelector<HTMLAnchorElement>('a[href^="https://outlook.office.com"]');
    expect(link?.rel).toContain('noopener');
  });

  it('confirms when automatic sync is on and moves between months', async () => {
    const { fixture, api, page } = await render({ outlookAutoSync: true });
    expect(page.textContent).toContain('Automatic Outlook calendar is on');
    [...page.querySelectorAll('button')]
      .find((button) => button.getAttribute('aria-label') === 'Next month')!
      .click();
    fixture.detectChanges();
    expect(api.get).toHaveBeenCalledTimes(2);
  });

  it('labels sync states', () => {
    expect(outlookLabel('pending')).toBe('Adding to Outlook');
    expect(outlookLabel('failed')).toBe('Outlook sync failed');
    expect(outlookLabel('skipped')).toBe('');
    expect(outlookLabel(null)).toBe('');
  });
});
