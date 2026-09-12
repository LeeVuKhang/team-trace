import { ChangeDetectionStrategy, Component, input } from '@angular/core';
@Component({
  selector: 'app-feedback',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `<div [attr.role]="tone() === 'error' ? 'alert' : 'status'" aria-atomic="true">
    @if (message()) {
      <p [class.error]="tone() === 'error'">{{ message() }}</p>
    }
  </div>`,
  styles: `
    p {
      margin: 16px 0;
      padding: 13px 16px;
      border: 1px solid #c2d9ca;
      border-radius: 8px;
      background: var(--tint);
      color: var(--teal);
      font-size: 13px;
      line-height: 1.65;
    }
    .error {
      background: #fbefee;
      border-color: #e4c5c2;
      color: var(--danger);
    }
  `,
})
export class Feedback {
  readonly message = input('');
  readonly tone = input<'success' | 'error'>('success');
}
