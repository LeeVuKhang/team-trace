import { ChangeDetectionStrategy, Component, computed, inject } from '@angular/core';
import { rxResource } from '@angular/core/rxjs-interop';
import { RouterLink } from '@angular/router';
import { catchError, forkJoin, map, of } from 'rxjs';
import { AuthService } from '../../../core/auth/auth';
import { WorkspaceSession } from '../../../core/state/workspace-session';
import { Icon } from '../../../shared/icon/icon';
import { Button } from '../../../shared/ui/button';
import { PageHeader } from '../../../shared/ui/page-header/page-header';
import { StatusTag } from '../../../shared/ui/status-tag/status-tag';
import { ReviewApi } from '../../persisted-review/review-api';
import { IntegrationSummary, integrationRegistry } from '../integration-registry';

@Component({
  selector: 'app-integration-catalog',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [Button, Icon, PageHeader, RouterLink, StatusTag],
  templateUrl: './integration-catalog.html',
  styles: `
    .app-title {
      display: flex;
      align-items: center;
      flex-wrap: wrap;
      column-gap: 12px;
      row-gap: 6px;
    }
    .integration-row {
      flex-wrap: wrap;
    }
    @media (max-width: 540px) {
      .integration-row a {
        margin-left: 64px;
      }
      .integration-row .tt-row-main {
        flex-basis: calc(100% - 64px);
      }
    }
    @media (max-width: 360px) {
      .integration-row a {
        margin-left: 0;
      }
    }
  `,
})
export class IntegrationCatalog {
  protected readonly auth = inject(AuthService);
  protected readonly space = inject(WorkspaceSession);
  private readonly api = inject(ReviewApi);
  protected readonly entries = integrationRegistry;
  protected readonly canManage = computed(
    () => this.space.access()?.role === 'Owner' && this.space.access()?.canWrite,
  );
  protected readonly summaries = rxResource({
    params: () => this.space.path(),
    stream: ({ params }) =>
      forkJoin(
        this.entries.map((entry) =>
          entry.summary(this.api, params).pipe(
            catchError(() => of<IntegrationSummary>({ status: 'Unavailable' })),
            map((summary) => [entry.id, summary] as const),
          ),
        ),
      ).pipe(map((summaries) => Object.fromEntries(summaries))),
  });
}
