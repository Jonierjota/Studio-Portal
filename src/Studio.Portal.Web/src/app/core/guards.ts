import { inject } from '@angular/core';
import { CanActivateFn, Router } from '@angular/router';
import { SessionStore } from './session';

/** Requiere sesión completa (con MFA si la política lo exige) y organización activa. */
export const sessionGuard: CanActivateFn = async (_route, state) => {
  const store = inject(SessionStore);
  const router = inject(Router);
  const me = store.me() ?? (await store.refresh());
  if (!me) return router.createUrlTree(['/login'], { queryParams: { returnUrl: state.url } });
  if (!me.mfa.complete) return router.createUrlTree([me.mfa.enabled ? '/login' : '/seguridad/mfa']);
  if (!me.activeTenant && !state.url.startsWith('/plataforma') && !state.url.startsWith('/perfil'))
    return router.createUrlTree(['/organizacion'], { queryParams: { returnUrl: state.url } });
  return true;
};

/** La interfaz oculta lo que no corresponde, pero la autorización real ocurre en el servidor. */
export const permissionGuard = (check: (s: SessionStore) => boolean): CanActivateFn => () => {
  const store = inject(SessionStore);
  return check(store) ? true : inject(Router).createUrlTree(['/inicio']);
};
