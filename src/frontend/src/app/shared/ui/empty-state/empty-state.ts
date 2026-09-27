import { ChangeDetectionStrategy, Component, input } from '@angular/core';
import { Icon, IconName } from '../../icon/icon';
@Component({
  selector: 'app-empty-state',
  imports: [Icon],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `<section [class.panel]="appearance() === 'panel'">
    <div class="symbol"><app-icon [name]="icon()" /></div>
    <h2>{{ title() }}</h2>
    <p>{{ description() }}</p>
    <ng-content />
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
      padding: 48px 24px;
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
    h2 {
      font-size: 21px;
      margin: 0;
    }
    p {
      max-width: 380px;
      margin: 12px auto 22px;
      color: var(--body);
      font-size: 14px;
    }
  `,
})
export class EmptyState {
  readonly title = input.required<string>();
  readonly description = input.required<string>();
  readonly icon = input<IconName>('inbox');
  readonly appearance = input<'plain' | 'panel'>('plain');
}
