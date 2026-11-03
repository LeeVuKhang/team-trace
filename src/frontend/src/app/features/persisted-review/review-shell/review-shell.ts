import { Component, HostListener, inject } from '@angular/core';
import { ActivatedRoute, Router, RouterLink, RouterOutlet } from '@angular/router';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { ReviewContext } from '../review-context';
@Component({
  selector: 'app-review-shell',
  imports: [RouterLink, RouterOutlet],
  providers: [ReviewContext],
  templateUrl: './review-shell.html',
  styleUrls: ['../review-ui.scss', './review-shell.scss'],
})
export class ReviewShell {
  readonly router = inject(Router);
  readonly context = inject(ReviewContext);
  constructor() {
    inject(ActivatedRoute)
      .paramMap.pipe(takeUntilDestroyed())
      .subscribe((p) => this.context.open(p.get('workspaceId')!, p.get('meetingId')!));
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
