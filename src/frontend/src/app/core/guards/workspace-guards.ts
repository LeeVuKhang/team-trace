import { inject } from '@angular/core';
import { CanActivateFn, CanDeactivateFn, Router } from '@angular/router';
import { WorkspaceDirectory } from '../state/workspace-directory';
export interface UnsavedPage {
  hasUnsavedChanges(): boolean;
}
export const workspaceGuard: CanActivateFn = (route) => {
  const directory = inject(WorkspaceDirectory);
  return (
    directory.activate(route.paramMap.get('workspaceId') ?? '') ||
    inject(Router).createUrlTree(['/workspace-unavailable'])
  );
};
export const unsavedChangesGuard: CanDeactivateFn<UnsavedPage> = (page) =>
  !page.hasUnsavedChanges() || window.confirm('Discard unsaved changes and leave this page?');
