import { ChangeDetectionStrategy, Component, input } from '@angular/core';
import { RouterLink } from '@angular/router';
import { ReviewOutcome } from '../../../../core/state/sample-workspace';
import { Icon } from '../../../../shared/icon/icon';
import { StatusTag, StatusTone } from '../../../../shared/ui/status-tag/status-tag';

@Component({
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [Icon, RouterLink, StatusTag],
  selector: 'app-outcome-card',
  template: `
    <a class="outcome-card" [routerLink]="[reviewPath(), meetingId(), outcome().id]">
      <span class="kind-icon"
        ><app-icon [name]="outcome().kind === 'task' ? 'checkCircle' : 'meeting'"
      /></span>
      <span class="outcome-copy">
        <span class="outcome-meta">
          <span>{{ label() }}</span>
          <app-status-tag [label]="statusLabel()" [tone]="tone()" />
        </span>
        <strong>{{ outcome().title }}</strong>
        @if (outcome().kind === 'task') {
          <small
            >{{ outcome().owner || 'Owner not stated' }} ·
            {{ outcome().due || 'No deadline stated' }}</small
          >
        } @else {
          <small>{{ outcome().speaker }} · {{ outcome().timestamp }}</small>
        }
      </span>
      <app-icon class="chevron" name="chevron" />
    </a>
  `,
  styles: `
    .outcome-card {
      display: grid;
      min-height: 88px;
      align-items: center;
      gap: 14px;
      grid-template-columns: auto minmax(0, 1fr) auto;
      padding: 16px;
      border: 1px solid var(--line);
      border-radius: 10px;
      background: var(--surface);
      text-decoration: none;
      transition:
        border-color var(--fast),
        background var(--fast);
    }
    .outcome-card:hover {
      border-color: var(--strong-line);
      background: var(--canvas);
    }
    .kind-icon {
      display: grid;
      width: 38px;
      height: 38px;
      place-items: center;
      border-radius: 9px;
      background: var(--wash);
      color: var(--teal);
    }
    .kind-icon app-icon {
      width: 20px;
      height: 20px;
    }
    .outcome-copy {
      min-width: 0;
    }
    .outcome-meta {
      display: flex;
      align-items: center;
      gap: 10px;
      color: var(--muted);
      font-size: 11px;
      text-transform: uppercase;
    }
    strong {
      display: block;
      margin-top: 6px;
      overflow-wrap: anywhere;
      color: var(--ink);
      font-size: 14px;
    }
    small {
      display: block;
      margin-top: 5px;
      color: var(--muted);
    }
    .chevron {
      width: 15px;
      height: 15px;
      color: var(--muted);
    }
  `,
})
export class OutcomeCard {
  readonly outcome = input.required<ReviewOutcome>();
  readonly meetingId = input.required<string>();
  readonly reviewPath = input.required<string>();

  protected label(): string {
    return this.outcome().kind === 'summary'
      ? 'Summary'
      : this.outcome().kind === 'decision'
        ? 'Decision'
        : 'Task';
  }

  protected statusLabel(): string {
    return this.outcome().status === 'pending' ? 'Needs review' : this.outcome().status;
  }

  protected tone(): StatusTone {
    const status = this.outcome().status;
    return status === 'pending' ? 'draft' : status === 'confirmed' ? 'confirmed' : 'rejected';
  }
}
