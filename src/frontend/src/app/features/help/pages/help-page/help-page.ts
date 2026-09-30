import { ChangeDetectionStrategy, Component, inject } from '@angular/core';
import { RouterLink } from '@angular/router';
import { WorkspaceDirectory } from '../../../../core/state/workspace-directory';
import { Button } from '../../../../shared/ui/button';
import { PageHeader } from '../../../../shared/ui/page-header/page-header';
import { Icon } from '../../../../shared/icon/icon';
@Component({
  selector: 'app-help-page',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [RouterLink, Button, PageHeader, Icon],
  template: `
    <app-page-header
      eyebrow="A little guidance"
      title="From conversation to clarity"
      description="Four simple steps to turn meeting notes into outcomes your team can trust."
    >
      <a ttButton [routerLink]="directory.path('/meetings/import')"
        >Add a transcript <app-icon name="arrow"
      /></a>
    </app-page-header>
    <div class="guides">
      @for (guide of guides; track guide.step) {
        <details [open]="guide.step === '01'">
          <summary>
            <span class="step">{{ guide.step }}</span
            ><span>{{ guide.title }}</span
            ><app-icon name="chevron" />
          </summary>
          <div class="guide-content">
            <p>{{ guide.description }}</p>
            <a ttButton="quiet" [routerLink]="directory.path(guide.path)"
              >{{ guide.link }} <app-icon name="arrow"
            /></a>
          </div>
        </details>
      }
    </div>
    <section class="preview-note">
      <app-icon name="shield" />
      <div>
        <h2>About this sample workspace</h2>
        <p>
          Explore the experience with illustrative meeting data. Reviews, profile edits, and
          workspace settings are saved in this browser tab. A transcript you import stays in memory
          until this page is reloaded.
        </p>
        <p>
          AI analysis, invitations, and external integrations are not connected. Copying a handoff
          preview does not create Jira tasks. Microsoft and Google sign-in, when configured, use a
          separate account page and do not grant access to real workspace data.
        </p>
      </div>
    </section>
    <a class="text-link" routerLink="/workspaces"
      >Manage your workspaces <app-icon name="arrow"
    /></a>
  `,
  styles: `
    .guides {
      border: 1px solid var(--line);
      border-radius: 12px;
      background: var(--surface);
      overflow: hidden;
    }
    details + details {
      border-top: 1px solid var(--line);
    }
    summary {
      display: flex;
      align-items: center;
      gap: 20px;
      list-style: none;
      padding: 24px;
      cursor: pointer;
      font-size: 16px;
      font-weight: 600;
    }
    summary::-webkit-details-marker {
      display: none;
    }
    summary > app-icon {
      width: 18px;
      height: 18px;
      margin-left: auto;
    }
    details[open] summary > app-icon {
      transform: rotate(180deg);
    }
    .step {
      color: var(--teal);
      font: 500 12px var(--heading);
    }
    .guide-content {
      padding: 0 24px 24px 62px;
      max-width: 740px;
    }
    .guide-content p {
      margin: 0 0 12px;
      color: var(--body);
      font-size: 14px;
      line-height: 1.8;
    }
    .guide-content a {
      margin-left: -16px;
    }
    .preview-note {
      display: flex;
      gap: 16px;
      margin: 34px 0 20px;
      padding: 24px;
      background: var(--wash);
      border-radius: 12px;
    }
    .preview-note > app-icon {
      flex-shrink: 0;
      color: var(--teal);
    }
    h2 {
      margin: 0;
      font-size: 17px;
    }
    .preview-note p {
      font-size: 13px;
      color: var(--body);
      line-height: 1.75;
      margin: 12px 0 0;
    }
    @media (max-width: 600px) {
      summary {
        padding: 21px 18px;
        font-size: 14px;
        gap: 14px;
      }
      .guide-content {
        padding: 0 18px 20px;
      }
    }
  `,
})
export class HelpPage {
  protected readonly directory = inject(WorkspaceDirectory);
  protected readonly guides = [
    {
      step: '01',
      title: 'Bring the conversation in',
      description:
        'Open Add transcript to preview a local VTT or text transcript. Use the sample meetings to explore the review flow while AI analysis is unavailable.',
      path: '/meetings',
      link: 'Explore sample meetings',
    },
    {
      step: '02',
      title: 'Review the evidence',
      description:
        'Open a meeting in the review inbox. Read each draft next to its supporting speaker, timestamp, and quotation. Correct the description, owner, or deadline when needed.',
      path: '/review',
      link: 'Open review inbox',
    },
    {
      step: '03',
      title: 'Make the outcome official',
      description:
        'Confirm a reviewed outcome or reject a proposal that should not be used. Saving an edit keeps it as a draft. Only confirmation makes a task eligible for handoff.',
      path: '/confirmed',
      link: 'View confirmed outcomes',
    },
    {
      step: '04',
      title: 'Carry the context forward',
      description:
        'Choose confirmed tasks, review the handoff text, and copy it for your task tool. The evidence and review history stay in TeamTrace so your team can trace the result back.',
      path: '/history',
      link: 'Explore review history',
    },
  ];
}
