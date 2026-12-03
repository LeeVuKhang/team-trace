import { ChangeDetectionStrategy, Component, input } from '@angular/core';
import { ReviewOutcome } from '../../../../core/state/sample-workspace';
import { Icon } from '../../../../shared/icon/icon';

@Component({
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [Icon],
  selector: 'app-evidence-panel',
  template: `
    <section class="evidence-panel" aria-labelledby="evidence-title">
      <p class="panel-label" id="evidence-title"><app-icon name="link" /> Original conversation</p>
      <div class="byline">
        <span class="initials">{{ outcome().initials }}</span>
        <strong>{{ outcome().speaker }}</strong>
        <time>{{ outcome().timestamp }}</time>
      </div>
      <blockquote>“{{ outcome().quote }}”</blockquote>
      <p class="note">This source remains unchanged when draft details are edited.</p>
    </section>
  `,
  styles: `
    .evidence-panel {
      height: 100%;
      min-width: 0;
      overflow-wrap: anywhere;
      padding: 25px;
      border: 1px solid var(--line);
      border-radius: 12px;
      background: var(--tint);
    }
    .panel-label {
      display: flex;
      align-items: center;
      gap: 8px;
      margin: 0 0 20px;
      color: var(--teal);
      font-size: 11px;
      font-weight: 700;
      letter-spacing: 0.06em;
      text-transform: uppercase;
    }
    .panel-label app-icon {
      width: 16px;
      height: 16px;
    }
    .byline {
      display: grid;
      align-items: center;
      gap: 10px;
      grid-template-columns: auto minmax(0, 1fr) auto;
    }
    .initials {
      display: grid;
      width: 34px;
      height: 34px;
      place-items: center;
      border-radius: 50%;
      background: var(--teal);
      color: white;
      font-size: 11px;
    }
    .byline strong {
      font-size: 13px;
    }
    time {
      color: var(--muted);
      font-size: 12px;
    }
    blockquote {
      margin: 20px 0;
      color: var(--ink);
      font-size: 16px;
      line-height: 1.7;
    }
    .note {
      margin: 0;
      color: var(--body);
      font-size: 12px;
    }
  `,
})
export class EvidencePanel {
  readonly outcome = input.required<ReviewOutcome>();
}
