import {
  ChangeDetectionStrategy,
  Component,
  ElementRef,
  HostListener,
  inject,
  input,
  signal,
  viewChild,
} from '@angular/core';
import { Button } from '../button';
import { Icon } from '../../icon/icon';
@Component({
  selector: 'app-menu',
  imports: [Button, Icon],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `<button
      #trigger
      ttButton="quiet"
      type="button"
      [attr.aria-label]="label()"
      [attr.aria-expanded]="open()"
      [attr.aria-controls]="menuId"
      (click)="toggle()"
    >
      <ng-content select="[menuTrigger]" /><app-icon [name]="compact() ? 'more' : 'chevron'" />
    </button>
    @if (open()) {
      <div class="menu-panel" [id]="menuId" (click)="close()" (keydown.escape)="escape($event)">
        <ng-content />
      </div>
    }`,
  styles: `
    :host {
      display: inline-block;
      position: relative;
    }
    .menu-panel {
      position: absolute;
      right: 0;
      top: calc(100% + 6px);
      z-index: 35;
      min-width: 210px;
      max-width: calc(100vw - 48px);
      padding: 6px;
      background: var(--surface);
      border: 1px solid var(--strong-line);
      border-radius: 9px;
      box-shadow: 0 10px 32px #203b3714;
    }
  `,
})
export class Menu {
  readonly label = input.required<string>();
  readonly compact = input(true);
  readonly menuId = 'menu-' + crypto.randomUUID();
  protected readonly open = signal(false);
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);
  private readonly trigger = viewChild.required<ElementRef<HTMLButtonElement>>('trigger');
  protected toggle(): void {
    this.open.update((value) => !value);
    if (this.open())
      queueMicrotask(() =>
        this.host.nativeElement
          .querySelector<HTMLElement>('.menu-panel a, .menu-panel button')
          ?.focus(),
      );
  }
  protected close(): void {
    if (this.open()) {
      this.open.set(false);
      this.trigger().nativeElement.focus();
    }
  }
  protected escape(event: Event): void {
    event.stopPropagation();
    this.close();
    this.trigger().nativeElement.focus();
  }
  @HostListener('document:click', ['$event']) protected outside(event: Event): void {
    if (!this.host.nativeElement.contains(event.target as Node)) this.close();
  }
  @HostListener('focusout', ['$event']) protected blur(event: FocusEvent): void {
    if (event.relatedTarget && !this.host.nativeElement.contains(event.relatedTarget as Node))
      this.close();
  }
}
