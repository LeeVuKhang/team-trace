import { HttpErrorResponse, HttpInterceptorFn } from '@angular/common/http';
import { inject } from '@angular/core';
import { tap } from 'rxjs';
import { API_ORIGIN, AuthService } from './auth';

export const sessionExpiryInterceptor: HttpInterceptorFn = (request, next) => {
  const origin = inject(API_ORIGIN);
  const path = request.url.split(/[?#]/, 1)[0];
  const protectedPath = ['/api/workspaces', '/api/auth/csrf', '/api/auth/microsoft-graph'].some(
    (prefix) => path === origin + prefix || path.startsWith(origin + prefix + '/'),
  );
  if (!request.withCredentials || !protectedPath) return next(request);

  const auth = inject(AuthService);
  return next(request).pipe(
    tap({
      error: (error: unknown) => {
        if (
          error instanceof HttpErrorResponse &&
          error.status === 401 &&
          !auth.signingOut() &&
          auth.session().status !== 'expired'
        ) {
          void auth.refreshSession({ background: true });
        }
      },
    }),
  );
};
