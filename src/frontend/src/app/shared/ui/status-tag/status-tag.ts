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
      min-height: 23px;
      gap: 6px;
      overflow-wrap: anywhere;
      align-items: center;
      padding: 2px 8px;
      border-radius: 5px;
      background: var(--wash);
      color: var(--body);
      font-size: 11px;
      font-weight: 750;
      letter-spacing: 0.02em;
      text-transform: capitalize;
    }
    .tag::before {
      content: '';
      width: 5px;
      height: 5px;
      flex: 0 0 5px;
      border-radius: 50%;
      background: currentColor;
    }
    .draft {
      background: var(--amber-bg);
      color: var(--amber);
    }
    .confirmed {
      background: var(--success-bg);
      color: var(--success);
    }
    .rejected {
      background: var(--danger-bg);
      color: var(--danger);
    }
  `,
})
export class StatusTag {
  readonly label = input.required<string>();
  readonly tone = input<StatusTone>('neutral');
}
