import { ChangeDetectionStrategy, Component, input } from '@angular/core';

export type StatusTone = 'draft' | 'confirmed' | 'rejected' | 'neutral';

@Component({
  changeDetection: ChangeDetectionStrategy.OnPush,
  selector: 'app-status-tag',
  template: `<span
    class="tag"
    [class.draft]="tone() === 'draft'"
    [class.confirmed]="tone() === 'confirmed'"
    [class.rejected]="tone() === 'rejected'"
    >{{ label() }}</span
  >`,
  styles: `
    :host {
      display: inline-flex;
    }
    .tag {
      display: inline-flex;
      min-height: 26px;
      align-items: center;
      padding: 4px 9px;
      border: 1px solid var(--line);
      border-radius: 999px;
      background: var(--wash);
      color: var(--body);
      font-size: 11px;
      font-weight: 650;
      letter-spacing: 0.02em;
      text-transform: capitalize;
    }
    .draft {
      border-color: #e2d5b7;
      background: var(--amber-bg);
      color: var(--amber);
    }
    .confirmed {
      border-color: #bdd7c5;
      background: var(--tint);
      color: var(--teal);
    }
    .rejected {
      border-color: #e4c5c2;
      background: #fbefee;
      color: var(--danger);
    }
  `,
})
export class StatusTag {
  readonly label = input.required<string>();
  readonly tone = input<StatusTone>('neutral');
}
