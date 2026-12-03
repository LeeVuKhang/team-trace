import { ChangeDetectionStrategy, Component, input } from '@angular/core';
import { Icon, IconName } from '../../icon/icon';
@Component({
  selector: 'app-empty-state',
  imports: [Icon],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `<section [class.panel]="appearance() === 'panel'">
    <div class="symbol"><app-icon [name]="icon()" /></div>
    @if (pageHeading()) {
      <h1>{{ title() }}</h1>
    } @else {
      <h2>{{ title() }}</h2>
    }
    <p>{{ description() }}</p>
    <div class="actions"><ng-content /></div>
  </section>`,
  styles: `
    :host {
      display: block;
    }
    .panel {
      border: 1px solid var(--line);
      border-radius: 12px;
      background: var(--wash);
    }
    section {
      padding: clamp(28px, 5vw, 48px) clamp(14px, 4vw, 24px);
      overflow-wrap: anywhere;
      text-align: center;
    }
    .symbol {
      display: grid;
      place-items: center;
      margin: 0 auto 18px;
      width: 52px;
      height: 52px;
      border-radius: 14px;
      background: var(--tint);
      color: var(--teal);
    }
    .actions {
      display: flex;
      flex-wrap: wrap;
      align-items: center;
      justify-content: center;
      gap: 10px;
      margin-top: 22px;
    }
    .actions:empty {
      display: none;
    }
    h1 {
      margin: 0;
      font-size: clamp(25px, 4vw, 31px);
    }
    h2 {
      font-size: 21px;
      margin: 0;
    }
    p {
      max-width: 380px;
      margin: 12px auto 0;
      color: var(--body);
      font-size: 14px;
    }
  `,
})
export class EmptyState {
  readonly title = input.required<string>();
  readonly description = input.required<string>();
  readonly pageHeading = input(false);
  readonly icon = input<IconName>('inbox');
  readonly appearance = input<'plain' | 'panel'>('plain');
}
