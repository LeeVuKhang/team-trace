import { Component } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { Menu } from './menu';

@Component({
  imports: [Menu],
  template: `<app-menu label="Actions">
      <button type="button">First action</button>
      <button type="button">Last action</button>
    </app-menu>
    <button class="outside" type="button">Next control</button>`,
})
class MenuHost {}

describe('Menu keyboard focus', () => {
  async function setup() {
    const fixture = TestBed.createComponent(MenuHost);
    await fixture.whenStable();
    const root: HTMLElement = fixture.nativeElement;
    const trigger = root.querySelector<HTMLButtonElement>('[aria-controls]')!;
    const panel = root.querySelector<HTMLElement>('.menu-panel')!;
    const outside = root.querySelector<HTMLButtonElement>('.outside')!;
    trigger.focus();
    trigger.click();
    await fixture.whenStable();
    return { fixture, trigger, panel, outside };
  }

  it('focuses the first action after opening', async () => {
    const { trigger, panel } = await setup();
    expect(trigger.getAttribute('aria-expanded')).toBe('true');
    expect(document.activeElement).toBe(panel.querySelector('button'));
  });

  it('closes without moving focus back when leaving the menu', async () => {
    const { fixture, trigger, panel, outside } = await setup();
    outside.focus();
    await fixture.whenStable();
    expect(document.activeElement).toBe(outside);
    expect(panel.hidden).toBe(true);
    expect(trigger.getAttribute('aria-expanded')).toBe('false');
  });

  it('does not steal focus when another control is clicked', async () => {
    const { fixture, panel, outside } = await setup();
    outside.focus();
    outside.click();
    await fixture.whenStable();
    expect(document.activeElement).toBe(outside);
    expect(panel.hidden).toBe(true);
  });

  it('restores focus on Escape and stops dismissal of a containing drawer', async () => {
    const { fixture, trigger, panel } = await setup();
    const event = new KeyboardEvent('keydown', { key: 'Escape', bubbles: true, cancelable: true });
    panel.querySelector('button')!.dispatchEvent(event);
    await fixture.whenStable();
    expect(event.defaultPrevented).toBe(true);
    expect(panel.hidden).toBe(true);
    expect(document.activeElement).toBe(trigger);
  });

  it('restores the trigger after an action and retains a valid controls target', async () => {
    const { fixture, trigger, panel } = await setup();
    panel.querySelector('button')!.click();
    await fixture.whenStable();
    expect(panel.hidden).toBe(true);
    expect(document.activeElement).toBe(trigger);
    expect(document.getElementById(trigger.getAttribute('aria-controls')!)).toBe(panel);
  });
});
