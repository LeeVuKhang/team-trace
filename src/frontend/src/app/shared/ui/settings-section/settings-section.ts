import { ChangeDetectionStrategy, Component, input } from '@angular/core';
@Component({
  selector: 'app-settings-section',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `<section>
    <header>
      <h2>{{ title() }}</h2>
      @if (description()) {
        <p>{{ description() }}</p>
      }
    </header>
    <ng-content />
  </section>`,
  styles: `
    :host {
      display: block;
      margin-bottom: 24px;
    }
    section {
      padding: 28px;
      border: 1px solid var(--line);
      border-radius: 12px;
      background: var(--surface);
    }
    header {
      margin-bottom: 26px;
    }
    h2 {
      margin: 0;
      font-size: 18px;
    }
    p {
      margin: 8px 0 0;
      color: var(--body);
      font-size: 13px;
      line-height: 1.65;
    }
    @media (max-width: 600px) {
      section {
        padding: 22px 18px;
      }
    }
  `,
})
export class SettingsSection {
  readonly title = input.required<string>();
  readonly description = input('');
}
