import {
  ChangeDetectionStrategy,
  Component,
  ElementRef,
  afterRenderEffect,
  inject,
  input,
} from '@angular/core';
@Component({
  selector: 'app-feedback',
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { '[attr.tabindex]': 'focusOnShow() ? -1 : null' },
  template: `<div [attr.role]="tone() === 'error' ? 'alert' : 'status'" aria-atomic="true">
    @if (message()) {
      <div class="message" [class.error]="tone() === 'error'">
        <p>{{ message() }}</p>
        <ng-content />
      </div>
    }
  </div>`,
  styles: `
    .message {
      margin: 16px 0;
      padding: 13px 16px;
      border: 1px solid var(--success-line);
      border-radius: 8px;
      background: var(--success-bg);
      color: var(--success);
      font-size: 13px;
      line-height: 1.65;
    }
    p {
      margin: 0;
    }
    .error {
      background: var(--danger-bg);
      border-color: var(--danger-line);
      color: var(--danger);
    }
  `,
})
export class Feedback {
  readonly message = input('');
  readonly focusOnShow = input(false);
  readonly tone = input<'success' | 'error'>('success');
  private readonly element = inject<ElementRef<HTMLElement>>(ElementRef);

  constructor() {
    afterRenderEffect(() => {
      if (this.focusOnShow() && this.message()) this.element.nativeElement.focus();
    });
  }
}
