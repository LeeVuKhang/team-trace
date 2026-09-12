import { Directive, input } from '@angular/core';
export type ButtonVariant = 'primary' | 'secondary' | 'quiet' | 'danger';
@Directive({
  selector: 'button[ttButton], a[ttButton]',
  host: {
    class: 'tt-button',
    '[attr.data-variant]': 'ttButton()',
    '[class.primary]': "ttButton() === 'primary'",
  },
})
export class Button {
  readonly ttButton = input<ButtonVariant, ButtonVariant | ''>('primary', {
    transform: (value) => value || 'primary',
  });
}
