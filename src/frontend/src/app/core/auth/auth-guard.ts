import { inject } from '@angular/core';
import { CanActivateFn, Router } from '@angular/router';
import { AuthService } from './auth';
import { accountReturnUrl } from './auth-models';

export const authGuard: CanActivateFn = async (_route, state) => {
  const auth = inject(AuthService);
  const router = inject(Router);
  const session = await auth.refreshSession();
  return (
    session.status === 'authenticated' ||
    router.createUrlTree([session.status === 'expired' ? '/session-ended' : '/login'], {
      queryParams: {
        returnUrl: accountReturnUrl(state.url),
        ...(session.status === 'unavailable' ? { session: 'unavailable' } : {}),
      },
    })
  );
};
