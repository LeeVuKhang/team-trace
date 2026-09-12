import { ChangeDetectionStrategy, Component, input } from '@angular/core';
@Component({
  selector: 'app-page-header',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `<header>
    <div>
      <p class="eyebrow">{{ eyebrow() }}</p>
      <h1>{{ title() }}</h1>
      <p class="description">{{ description() }}</p>
    </div>
    <div class="action"><ng-content /></div>
  </header>`,
  styles: `
    :host {
      display: block;
      margin-bottom: 32px;
    }
    header {
      display: flex;
      align-items: center;
      justify-content: space-between;
      gap: 24px;
    }
    header > div:first-child {
      min-width: 0;
    }
    .eyebrow {
      margin: 0 0 10px;
      color: var(--teal);
      font-size: 10px;
      font-weight: 750;
      letter-spacing: 0.16em;
      text-transform: uppercase;
    }
    h1 {
      margin: 0;
      font-size: clamp(27px, 3vw, 34px);
      line-height: 1.3;
      overflow-wrap: anywhere;
    }
    .description {
      margin: 12px 0 0;
      color: var(--body);
      font-size: 14px;
      line-height: 1.7;
      max-width: 560px;
    }
    .action {
      flex-shrink: 0;
    }
    .action:empty {
      display: none;
    }
    @media (max-width: 600px) {
      header {
        align-items: flex-start;
        flex-direction: column;
        gap: 20px;
      }
    }
  `,
})
export class PageHeader {
  readonly title = input.required<string>();
  readonly description = input('');
  readonly eyebrow = input('TeamTrace');
}
