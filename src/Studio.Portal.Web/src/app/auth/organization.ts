import { Component, inject, signal } from '@angular/core';
import { ActivatedRoute, Router } from '@angular/router';
import { Api, problemMessage } from '../core/api';
import { SessionStore } from '../core/session';
import { AuthLayout } from './auth-layout';
import { navigateAfterLogin, safeReturnUrl } from './return-url';

/** Selector de organización: el cambio lo valida el servidor y descarta el contexto anterior. */
@Component({
  imports: [AuthLayout],
  template: `
    <app-auth-layout heading="Elige una organización" subtitle="Tus permisos dependen de la organización activa.">
      @if (error()) { <div class="alert error" role="alert">{{ error() }}</div> }
      <div class="stack mt">
        @for (t of store.me()?.tenants ?? []; track t.key) {
          <button class="btn secondary" type="button" (click)="choose(t.key)" [disabled]="busy()">{{ t.name }}</button>
        } @empty {
          <div class="alert warn">No perteneces a ninguna organización activa. Pide una invitación a tu administrador.</div>
          @if (store.isPlatformAdmin()) { <button class="btn" type="button" (click)="go('/plataforma/organizaciones')">Ir a plataforma</button> }
        }
      </div>
    </app-auth-layout>
  `,
})
export class OrganizationPage {
  protected readonly store = inject(SessionStore);
  private readonly api = inject(Api);
  private readonly router = inject(Router);
  private readonly route = inject(ActivatedRoute);
  readonly busy = signal(false);
  readonly error = signal('');

  constructor() { if (!this.store.me()) void this.store.refresh(); }

  go(url: string): void { void this.router.navigateByUrl(url); }

  async choose(key: string): Promise<void> {
    this.busy.set(true);
    this.error.set('');
    try {
      await this.api.post('/api/v1/auth/switch-tenant', { tenantKey: key });
      await this.store.refresh();
      navigateAfterLogin(safeReturnUrl(this.route.snapshot.queryParamMap.get('returnUrl')), (u) => this.router.navigateByUrl(u), true);
    } catch (e) { this.error.set(problemMessage(e)); } finally { this.busy.set(false); }
  }
}
