import { HttpErrorResponse } from '@angular/common/http';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { of, throwError } from 'rxjs';
import { WorkspaceSession } from '../../../core/state/workspace-session';
import { ReviewApi } from '../../persisted-review/review-api';
import { JiraSettings } from './jira-settings';

describe('Jira workspace setup', () => {
  beforeEach(() => {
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
  });

  afterEach(() => {
    TestBed.resetTestingModule();
    Reflect.deleteProperty(HTMLDialogElement.prototype, 'showModal');
    Reflect.deleteProperty(HTMLDialogElement.prototype, 'close');
  });

  async function render(role: string, oauthEnabled = true, managedTarget = false) {
    const api = {
      get: vi.fn((path: string) => {
        if (path.endsWith('/jira/oauth')) return of({ enabled: oauthEnabled });
        if (path.endsWith('/integration-targets'))
          return of(
            managedTarget
              ? [
                  {
                    reference: 'managed-test',
                    baseUrl: 'https://fixture.atlassian.net',
                    projectId: '10001',
                    issueTypeId: '10002',
                  },
                ]
              : [],
          );
        return of({ items: [], nextCursor: null });
      }),
      post: vi.fn(() =>
        throwError(
          () => new HttpErrorResponse({ status: 422, error: { code: 'JiraInvalidProject' } }),
        ),
      ),
    };
    TestBed.configureTestingModule({
      imports: [JiraSettings],
      providers: [
        provideRouter([]),
        { provide: ReviewApi, useValue: api },
        {
          provide: WorkspaceSession,
          useValue: {
            path: () => '/workspace',
            access: () => ({ role, canWrite: true }),
            workspace: () => ({ name: 'Test workspace' }),
          },
        },
      ],
    });
    const fixture = TestBed.createComponent(JiraSettings);
    fixture.detectChanges();
    await fixture.whenStable();
    return { fixture, api, page: fixture.nativeElement as HTMLElement };
  }

  it('gives the owner an Atlassian setup form with no managed targets', async () => {
    const { fixture, api, page } = await render('Owner');
    [...page.querySelectorAll('button')]
      .find((button) => button.textContent.includes('Set up Jira'))!
      .click();
    fixture.detectChanges();
    await fixture.whenStable();
    const submit = page.querySelector<HTMLButtonElement>('form button[type="submit"]')!;
    expect(submit.textContent).toContain('Continue to Atlassian');
    expect(submit.disabled).toBe(true);
    for (const [selector, value] of [
      ['#jira-site', 'https://fixture.atlassian.net'],
      ['#jira-project-key', 'TEST'],
    ]) {
      const input = page.querySelector<HTMLInputElement>(selector)!;
      input.value = value;
      input.dispatchEvent(new Event('input'));
    }
    fixture.detectChanges();
    await fixture.whenStable();
    expect(submit.disabled).toBe(false);
    submit.click();
    await fixture.whenStable();
    expect(api.post).toHaveBeenCalledWith('/workspace/integration-connections/jira/oauth', {
      site: 'https://fixture.atlassian.net',
      projectKey: 'TEST',
      issueType: 'Task',
    });
    expect(page.textContent).toContain('Enter a Jira Cloud site URL');
  });

  it('withholds the setup action from a workspace manager', async () => {
    const { api, page } = await render('Manager');
    expect(page.textContent).toContain('A workspace owner can set up Jira');
    expect(page.textContent).not.toContain('Continue to Atlassian');
    expect(api.get).toHaveBeenCalledTimes(1);
  });

  it('offers the API-token project when Atlassian sign-in is disabled', async () => {
    const { fixture, page } = await render('Owner', false, true);
    [...page.querySelectorAll('button')]
      .find((button) => button.textContent.includes('Set up Jira'))!
      .click();
    fixture.detectChanges();
    await fixture.whenStable();
    expect(page.textContent).toContain('Project 10001');
    expect(page.textContent).toContain('Connect project');
    expect(page.textContent).not.toContain('No Jira project is configured for this workspace');
  });

  it('explains both setup options when the workspace has no Jira destination', async () => {
    const { fixture, page } = await render('Owner', false);
    [...page.querySelectorAll('button')]
      .find((button) => button.textContent.includes('Set up Jira'))!
      .click();
    fixture.detectChanges();
    await fixture.whenStable();
    expect(page.textContent).toContain('No Jira project is configured for this workspace');
    expect(page.textContent).toContain('using an API token');
  });
});
