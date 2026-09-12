import { ChangeDetectionStrategy, Component, input } from '@angular/core';

export type IconName =
  | 'search'
  | 'settings'
  | 'bell'
  | 'help'
  | 'close'
  | 'more'
  | 'users'
  | 'mail'
  | 'grid'
  | 'filter'
  | 'arrow'
  | 'back'
  | 'calendar'
  | 'check'
  | 'checkCircle'
  | 'chevron'
  | 'clock'
  | 'copy'
  | 'home'
  | 'inbox'
  | 'link'
  | 'meeting'
  | 'menu'
  | 'plus'
  | 'shield'
  | 'upload'
  | 'user';

@Component({
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { 'aria-hidden': 'true' },
  selector: 'app-icon',
  styleUrl: './icon.scss',
  templateUrl: './icon.html',
})
export class Icon {
  readonly name = input.required<IconName>();
}
