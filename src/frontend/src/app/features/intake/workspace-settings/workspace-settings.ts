import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  computed,
  inject,
  signal,
} from '@angular/core';
import { FormsModule } from '@angular/forms';
import { toSignal, rxResource } from '@angular/core/rxjs-interop';
import { ActivatedRoute } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { WorkspaceSession } from '../../../core/state/workspace-session';
import { Icon } from '../../../shared/icon/icon';
import { Button } from '../../../shared/ui/button';
import { Feedback } from '../../../shared/ui/feedback/feedback';
import { FormField } from '../../../shared/ui/form-field/form-field';
import { SettingsSection } from '../../../shared/ui/settings-section/settings-section';
import { StatusTag } from '../../../shared/ui/status-tag/status-tag';
import { ReviewApi, reviewError } from '../../persisted-review/review-api';
import { Member, Page, uniqueRecords } from '../../persisted-review/review-models';

@Component({
  selector: 'app-workspace-settings',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [FormsModule, Icon, Button, Feedback, FormField, SettingsSection, StatusTag],
  templateUrl: './workspace-settings.html',
  styleUrl: './workspace-settings.scss',
})
export class WorkspaceSettings {
  private readonly route = inject(ActivatedRoute);
  private readonly api = inject(ReviewApi);
  private readonly destroy = inject(DestroyRef);
  protected readonly space = inject(WorkspaceSession);
  private readonly data = toSignal(this.route.data, { requireSync: true });
  protected readonly section = computed(() => this.data()['section']);
  protected readonly query = signal('');
  protected readonly search = signal('');
  protected readonly members = rxResource({
    params: () =>
      this.section() === 'members' ? { path: this.space.path(), search: this.search() } : undefined,
    stream: ({ params }) =>
      this.api.get<Page<Member>>(params.path + '/review-members', { search: params.search }),
  });
  protected readonly busy = signal(false);
  protected readonly error = signal('');
  protected readonly errorText = reviewError;

  protected find(): void {
    this.search.set(this.query().trim());
    this.error.set('');
  }

  protected initials(member: Member): string {
    return (
      member.displayName
        ?.trim()
        .split(/\s+/)
        .slice(0, 2)
        .map((word) => word[0])
        .join('')
        .toUpperCase() || '–'
    );
  }

  protected async moreMembers(current: Page<Member>): Promise<void> {
    if (this.busy() || !current.nextCursor) return;
    const path = this.space.path();
    this.busy.set(true);
    this.error.set('');
    try {
      const next = await firstValueFrom(
        this.api.get<Page<Member>>(path + '/review-members', {
          search: this.search(),
          cursor: current.nextCursor,
        }),
      );
      if (
        !this.destroy.destroyed &&
        path === this.space.path() &&
        this.members.hasValue() &&
        this.members.value() === current
      ) {
        this.members.set({
          items: uniqueRecords([...current.items, ...next.items]),
          nextCursor: next.nextCursor,
        });
      }
    } catch (error) {
      this.error.set(reviewError(error));
    } finally {
      this.busy.set(false);
    }
  }
}
