/** Solo se aceptan rutas relativas del mismo portal (evita redirecciones abiertas). */
export function safeReturnUrl(value: string | null | undefined): string | null {
  if (!value || !value.startsWith('/') || value.startsWith('//') || value.startsWith('/\\')) return null;
  return value;
}

/** /connect/* lo atiende el servidor (OIDC): requiere navegación completa. */
export function navigateAfterLogin(returnUrl: string | null, fallback: (url: string) => void, hasTenant: boolean): void {
  if (returnUrl?.startsWith('/connect/')) { window.location.assign(returnUrl); return; }
  if (!hasTenant) { fallback('/organizacion' + (returnUrl ? '?returnUrl=' + encodeURIComponent(returnUrl) : '')); return; }
  fallback(returnUrl ?? '/inicio');
}
