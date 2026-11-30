import { ChangeDetectionStrategy, Component, input } from '@angular/core';
import { Icon } from '../../icon/icon';

export type StepState = 'done' | 'current' | 'upcoming';
export interface ProgressStep {
  label: string;
  state: StepState;
}

/** Read-only overview of where a record is in a multi-step workflow. */
@Component({
  selector: 'app-progress-steps',
  imports: [Icon],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `<ol [attr.aria-label]="label()">
    @for (step of steps(); track step.label; let i = $index) {
      <li [class]="step.state" [attr.aria-current]="step.state === 'current' ? 'step' : null">
        <span class="marker" aria-hidden="true">
          @if (step.state === 'done') {
            <app-icon name="check" />
          } @else {
            {{ i + 1 }}
          }
        </span>
        <span class="text"
          >{{ step.label
          }}<span class="visually-hidden">{{
            step.state === 'done' ? ', complete' : step.state === 'current' ? ', current step' : ''
          }}</span></span
        >
      </li>
    }
  </ol>`,
  styles: `
    :host {
      display: block;
    }
    ol {
      display: flex;
      flex-wrap: wrap;
      gap: 8px 6px;
      margin: 0;
      padding: 0;
      list-style: none;
    }
    li {
      display: flex;
      align-items: center;
      gap: 8px;
      padding: 6px 12px 6px 6px;
      border: 1px solid var(--line);
      border-radius: 999px;
      background: var(--surface);
      color: var(--muted);
      font-size: 13px;
      font-weight: 600;
    }
    .marker {
      display: grid;
      place-items: center;
      width: 24px;
      height: 24px;
      flex-shrink: 0;
      border-radius: 50%;
      background: var(--wash);
      font-size: 12px;
    }
    .marker app-icon {
      width: 14px;
      height: 14px;
    }
    .done {
      color: var(--ink);
    }
    .done .marker {
      background: var(--tint);
      color: var(--teal);
    }
    .current {
      border-color: var(--teal);
      background: var(--tint);
      color: var(--teal);
    }
    .current .marker {
      background: var(--teal);
      color: white;
    }
    .visually-hidden {
      position: absolute;
      width: 1px;
      height: 1px;
      overflow: hidden;
      clip-path: inset(50%);
      white-space: nowrap;
    }
  `,
})
export class ProgressSteps {
  readonly steps = input.required<ProgressStep[]>();
  readonly label = input('Progress');
}
