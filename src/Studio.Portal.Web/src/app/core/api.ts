import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { firstValueFrom } from 'rxjs';

export interface Problem { title: string; status: number; code?: string; errors?: string[] | null; }

export interface Me {
  user: { id: string; email: string; displayName: string; hasPassword: boolean };
  activeTenant: { key: string; name: string; logoUrl?: string; primaryColor?: string } | null;
  tenants: { key: string; name: string }[];
  permissions: string[];
  scopedPermissions: string[];
  platformPermissions: string[];
  mfa: { enabled: boolean; required: boolean; complete: boolean };
  session: { id: string; idleTimeoutMinutes: number; absoluteExpiresAt: string; methods: string };
  policy: { passwordMinLength: number; passwordMaxLength: number };
}

export interface AppCard {
  publicationId: string; title: string; applicationKey: string; applicationName: string; category: string; icon: string;
  productKey: string; productName: string; resourceKey: string; version: string; favorite: boolean; lastOpenedAt: string | null;
}

/** Cliente de la API del portal. La sesión viaja en una cookie HttpOnly; nunca se guardan tokens en el navegador. */
@Injectable({ providedIn: 'root' })
export class Api {
  private readonly http = inject(HttpClient);

  get<T>(url: string, params?: Record<string, string | number | undefined>): Promise<T> {
    const clean: Record<string, string> = {};
    for (const [k, v] of Object.entries(params ?? {})) if (v !== undefined && v !== '') clean[k] = String(v);
    return firstValueFrom(this.http.get<T>(url, { params: clean }));
  }
  post<T>(url: string, body: unknown = {}): Promise<T> { return firstValueFrom(this.http.post<T>(url, body)); }
  put<T>(url: string, body: unknown = {}): Promise<T> { return firstValueFrom(this.http.put<T>(url, body)); }
  delete<T>(url: string): Promise<T> { return firstValueFrom(this.http.delete<T>(url)); }
  text(url: string): Promise<string> { return firstValueFrom(this.http.get(url, { responseType: 'text' })); }

  /** Pide un token CSRF nuevo (al iniciar y después de cada cambio de identidad). */
  csrf(): Promise<unknown> { return firstValueFrom(this.http.get('/api/v1/auth/csrf')); }
}

/** Mensaje legible para el usuario a partir de una respuesta de error. */
export function problemMessage(error: unknown): string {
  if (error instanceof HttpErrorResponse) {
    const p = error.error as Problem | null;
    if (p && typeof p === 'object' && p.title) return p.errors?.length ? `${p.title} ${p.errors.join(' ')}` : p.title;
    if (error.status === 0) return 'No fue posible conectar con el portal.';
    if (error.status === 403) return 'No tienes permiso para esta operación.';
  }
  return 'Ocurrió un error inesperado. Intenta de nuevo.';
}

export function problemCode(error: unknown): string | undefined {
  return error instanceof HttpErrorResponse ? (error.error as Problem | null)?.code : undefined;
}

/** El fragmento (#token=...) no viaja al servidor ni queda en registros; se borra de la barra al leerlo. */
export function takeFragmentToken(): string {
  const match = /token=([^&]+)/.exec(window.location.hash);
  if (match) history.replaceState(null, '', window.location.pathname + window.location.search);
  return match ? decodeURIComponent(match[1]) : '';
}
