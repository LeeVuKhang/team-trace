import { Component, HostListener, inject } from '@angular/core';
import {
  ActivatedRoute,
  Router,
  RouterLink,
  RouterLinkActive,
  RouterOutlet,
} from '@angular/router';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { combineLatest } from 'rxjs';
import { Button } from '../../../shared/ui/button';
import { Icon } from '../../../shared/icon/icon';
import { Feedback } from '../../../shared/ui/feedback/feedback';
import { ReviewContext } from '../review-context';
@Component({
  selector: 'app-review-shell',
  imports: [RouterLink, RouterLinkActive, RouterOutlet, Button, Icon, Feedback],
  providers: [ReviewContext],
  templateUrl: './review-shell.html',
  styleUrl: './review-shell.scss',
})
export class ReviewShell {
  readonly router = inject(Router);
  readonly context = inject(ReviewContext);
  constructor() {
    const route = inject(ActivatedRoute);
    combineLatest([route.parent!.paramMap, route.paramMap])
      .pipe(takeUntilDestroyed())
      .subscribe(([workspace, meeting]) =>
        this.context.open(workspace.get('workspaceId')!, meeting.get('meetingId')!),
      );
  }
  @HostListener('window:focus') focus() {
    if (!document.hidden) this.check();
  }
  @HostListener('document:visibilitychange') visible() {
    if (!document.hidden) this.check();
  }
  private async check() {
    const session = await this.context.auth.refreshSession();
    if (session.status === 'authenticated') this.context.refreshAccess();
  }
}
