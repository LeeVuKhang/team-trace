import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  ElementRef,
  afterNextRender,
  inject,
  input,
  output,
  viewChild,
} from '@angular/core';
import { Button } from '../button';
import { Icon } from '../../icon/icon';
@Component({
  selector: 'app-dialog',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [Button, Icon],
  template: `<dialog
    #dialog
    [class.side-panel]="placement() === 'side'"
    [attr.aria-labelledby]="headingId"
    [attr.aria-describedby]="description() ? headingId + '-description' : null"
    (cancel)="cancel($event)"
    (keydown)="containFocus($event)"
  >
    <header>
      <div>
        <h2 [id]="headingId">{{ title() }}</h2>
        @if (description()) {
          <p [id]="headingId + '-description'">{{ description() }}</p>
        }
      </div>
      <button
        ttButton="quiet"
        type="button"
        aria-label="Close dialog"
        [disabled]="closeDisabled()"
        (click)="closed.emit()"
      >
        @if (placement() === 'side') {
          <span>Close</span>
        }
        <app-icon name="close" />
      </button>
    </header>
    <ng-content />
  </dialog>`,
  styles: `
    dialog {
      width: min(520px, calc(100vw - 32px));
      max-height: calc(100dvh - 40px);
      overflow-y: auto;
      overscroll-behavior: contain;
      padding: 28px;
      border: 1px solid var(--line);
      border-radius: 16px;
      background: var(--surface);
      color: var(--ink);
      box-shadow: 0 24px 100px #14213b2a;
    }
    dialog.side-panel {
      box-sizing: border-box;
      inset: 0 0 0 auto;
      margin: 0;
      width: min(440px, 100%);
      max-width: 100%;
      height: 100dvh;
      max-height: 100dvh;
      border-radius: 0;
      border-width: 0 0 0 1px;
    }
    dialog::backdrop {
      background: var(--scrim);
    }
    header {
      display: flex;
      justify-content: space-between;
      align-items: flex-start;
      gap: 16px;
      margin-bottom: 25px;
    }
    header > div {
      min-width: 0;
    }
    header button {
      flex-shrink: 0;
      padding: 10px;
      margin: -8px -10px 0 0;
    }
    h2 {
      font-size: 23px;
      margin: 0;
    }
    p {
      margin: 9px 0 0;
      color: var(--body);
      font-size: 13px;
    }
    @media (max-width: 600px) {
      dialog {
        padding: 24px 20px;
      }
    }
  `,
})
export class Dialog {
  readonly placement = input<'center' | 'side'>('center');
  readonly title = input.required<string>();
  readonly description = input('');
  readonly closeDisabled = input(false);
  readonly returnFocusTo = input<HTMLElement>();
  readonly closed = output<void>();
  readonly headingId = 'dialog-' + crypto.randomUUID();
  private readonly dialog = viewChild.required<ElementRef<HTMLDialogElement>>('dialog');
  constructor() {
    let previous: HTMLElement | null = null;
    afterNextRender(() => {
      previous = this.returnFocusTo() ?? (document.activeElement as HTMLElement);
      this.dialog().nativeElement.showModal();
    });
    inject(DestroyRef).onDestroy(() => {
      this.dialog().nativeElement.close();
      queueMicrotask(() => {
        if (previous?.isConnected) previous.focus();
        else document.getElementById('main')?.focus();
      });
    });
  }
  protected containFocus(event: KeyboardEvent): void {
    if (event.key !== 'Tab') return;
    const controls = Array.from(
      this.dialog().nativeElement.querySelectorAll<HTMLElement>(
        'a[href], button, input, select, textarea, [tabindex]',
      ),
    ).filter(
      (element) =>
        element.tabIndex >= 0 && !element.matches(':disabled') && element.getClientRects().length,
    );
    const first = controls.at(0);
    const last = controls.at(-1);
    if (event.shiftKey && document.activeElement === first) {
      event.preventDefault();
      last?.focus();
    } else if (!event.shiftKey && document.activeElement === last) {
      event.preventDefault();
      first?.focus();
    }
  }
  protected cancel(event: Event): void {
    event.preventDefault();
    if (!this.closeDisabled()) this.closed.emit();
  }
}
