import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';
export interface TabOption {
  value: string;
  label: string;
  count?: number;
}
@Component({
  selector: 'app-tabs',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `<div class="tabs" [attr.aria-label]="label()" role="group">
    @for (item of options(); track item.value) {
      <button
        type="button"
        [attr.aria-pressed]="value() === item.value"
        (click)="changed.emit(item.value)"
      >
        {{ item.label }}
        @if (item.count !== undefined) {
          <span>{{ item.count }}</span>
        }
      </button>
    }
  </div>`,
  styles: `
    .tabs {
      display: flex;
      flex-wrap: wrap;
      gap: 4px;
      padding: 4px;
      border: 1px solid var(--line);
      border-radius: 9px;
      background: var(--wash);
    }
    button {
      display: inline-flex;
      align-items: center;
      gap: 7px;
      min-height: 38px;
      padding: 8px 13px;
      background: transparent;
      border-radius: 6px;
      color: var(--body);
      font-size: 12px;
    }
    button[aria-pressed='true'] {
      background: var(--surface);
      color: var(--teal);
      box-shadow: 0 1px 3px #203b3712;
      font-weight: 650;
    }
    span {
      font-size: 11px;
      color: var(--muted);
    }
  `,
})
export class Tabs {
  readonly options = input.required<TabOption[]>();
  readonly value = input.required<string>();
  readonly label = input('Filter list');
  readonly changed = output<string>();
}
