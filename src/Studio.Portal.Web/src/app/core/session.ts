import { Injectable, computed, inject, signal } from '@angular/core';
import { Api, Me } from './api';

/** Estado de la sesión del portal (lo dicta el servidor; el cliente solo lo refleja). */
@Injectable({ providedIn: 'root' })
export class SessionStore {
  private readonly api = inject(Api);
  readonly me = signal<Me | null>(null);
  readonly loaded = signal(false);

  readonly permissions = computed(() => new Set([...(this.me()?.permissions ?? []), ...(this.me()?.scopedPermissions ?? [])]));
  readonly platform = computed(() => new Set(this.me()?.platformPermissions ?? []));
  readonly isTenantAdmin = computed(() => ['portal.users.manage', 'portal.roles.manage', 'portal.security.manage', 'portal.audit.read', 'portal.catalog.manage', 'portal.publications.manage']
    .some((p) => this.permissions().has(p)));
  readonly isPlatformAdmin = computed(() => this.platform().size > 0);

  has(permission: string): boolean { return this.permissions().has(permission); }

  async refresh(): Promise<Me | null> {
    try {
      this.me.set(await this.api.get<Me>('/api/v1/me'));
    } catch {
      this.me.set(null);
    }
    this.loaded.set(true);
    return this.me();
  }

  async logout(global = false): Promise<void> {
    try { await this.api.post('/api/v1/auth/logout', { global }); } finally {
      this.me.set(null);
      await this.api.csrf();
    }
  }
}
