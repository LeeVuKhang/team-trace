import { ChangeDetectionStrategy, Component, computed, inject } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRoute } from '@angular/router';
import { WorkspaceSession } from '../../../core/state/workspace-session';
import { SettingsSection } from '../../../shared/ui/settings-section/settings-section';
import { StatusTag } from '../../../shared/ui/status-tag/status-tag';
import { PeopleManager } from '../../people/people-manager/people-manager';

@Component({
  selector: 'app-workspace-settings',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [SettingsSection, StatusTag, PeopleManager],
  templateUrl: './workspace-settings.html',
  styleUrl: './workspace-settings.scss',
})
export class WorkspaceSettings {
  private readonly route = inject(ActivatedRoute);
  protected readonly space = inject(WorkspaceSession);
  private readonly data = toSignal(this.route.data, { requireSync: true });
  protected readonly section = computed(() => this.data()['section']);
}
