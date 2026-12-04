import { inject } from '@angular/core';
import { CanActivateFn, Router } from '@angular/router';
import { accountSection } from './auth-models';

export const accountPanelEntry: CanActivateFn = (route) => {
  const router = inject(Router);
  const previous = router.lastSuccessfulNavigation()?.finalUrl?.root.children['primary']?.segments;
  const workspaceId =
    previous?.[0]?.path === 'app' && previous[1]?.path === 'workspaces' ? previous[2]?.path : null;
  // Only carry an explicit in-app workspace context. The shell loads access again.
  const destination = workspaceId ? ['/app/workspaces', workspaceId, 'home'] : ['/app/workspaces'];
  return router.createUrlTree(destination, {
    queryParams: { account: accountSection(route.data['mode']) ?? 'profile' },
  });
};
