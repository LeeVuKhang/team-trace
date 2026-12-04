import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { WorkspaceDirectory } from '../../../../core/state/workspace-directory';
import { Button } from '../../../../shared/ui/button';
import { PageHeader } from '../../../../shared/ui/page-header/page-header';
import { Tabs } from '../../../../shared/ui/tabs/tabs';
import { EmptyState } from '../../../../shared/ui/empty-state/empty-state';
import { Feedback } from '../../../../shared/ui/feedback/feedback';
import { ListToolbar } from '../../../../shared/ui/list-toolbar/list-toolbar';
import { Icon } from '../../../../shared/icon/icon';
@Component({
  selector: 'app-notifications-page',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [RouterLink, Button, PageHeader, Tabs, EmptyState, Feedback, ListToolbar, Icon],
  template: `
    <app-page-header
      [eyebrow]="directory.active().name"
      title="Notifications"
      description="A quieter way to keep up with the conversations that need you."
    >
      @if (directory.unreadCount()) {
        <button ttButton type="button" (click)="markAll()">
          <app-icon name="check" /> Mark all as read
        </button>
      } @else {
        <a ttButton [routerLink]="directory.path('/home')"
          >Back to workspace <app-icon name="arrow"
        /></a>
      }
    </app-page-header>
    <app-list-toolbar
      ><app-tabs
        [options]="tabs()"
        [value]="filter()"
        label="Notification filter"
        (changed)="filter.set($event)"
      /><a ttButton="quiet" routerLink="/demo/account/notifications"
        ><app-icon name="settings" /> Preferences</a
      ></app-list-toolbar
    >
    <div class="tt-panel">
      <ul class="tt-list">
        @for (item of visible(); track item.id) {
          <li class="tt-row" [class.unread]="!item.read">
            <span class="notification-icon"
              ><app-icon [name]="item.category === 'review' ? 'inbox' : 'clock'"
            /></span>
            <div class="tt-row-main">
              <h2>
                <a [routerLink]="directory.path(item.path)" (click)="directory.markRead(item.id)">{{
                  item.title
                }}</a>
                @if (!item.read) {
                  <span class="unread-label">Unread</span>
                }
              </h2>
              <p>{{ item.description }}</p>
              <div class="tt-meta">
                {{ item.category === 'review' ? 'Meeting review' : 'Workspace activity' }}
              </div>
            </div>
            @if (!item.read) {
              <button
                ttButton="quiet"
                type="button"
                [attr.aria-label]="'Mark as read: ' + item.title + ' — ' + item.description"
                (click)="directory.markRead(item.id)"
              >
                <app-icon name="check" />Read
              </button>
            }
          </li>
        }
      </ul>
      @if (!visible().length) {
        <app-empty-state
          title="You're all caught up"
          description="New sample review and activity notifications will appear here."
          icon="bell"
        />
      }
    </div>
    <app-feedback [message]="message()" />
  `,
  styles: `
    .unread {
      background: var(--wash);
    }
    .notification-icon {
      display: grid;
      place-items: center;
      width: 38px;
      height: 38px;
      border-radius: 50%;
      background: var(--tint);
      color: var(--teal);
      flex-shrink: 0;
    }
    .notification-icon app-icon {
      width: 18px;
      height: 18px;
    }
    .unread-label {
      display: inline-block;
      margin-left: 10px;
      color: var(--teal);
      font: 650 10px var(--font);
    }
  `,
})
export class NotificationsPage {
  protected readonly directory = inject(WorkspaceDirectory);
  protected readonly filter = signal('all');
  protected readonly message = signal('');
  protected readonly tabs = computed(() => [
    { value: 'all', label: 'All', count: this.directory.active().notifications.length },
    { value: 'unread', label: 'Unread', count: this.directory.unreadCount() },
  ]);
  protected readonly visible = computed(() =>
    this.directory.active().notifications.filter((item) => this.filter() === 'all' || !item.read),
  );
  protected markAll(): void {
    this.directory.markRead();
    this.message.set('All notifications in this workspace marked as read.');
  }
}
