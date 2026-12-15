import { Component, inject, signal } from '@angular/core';
import { DatePipe } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { Api, problemMessage } from '../core/api';
import { Reauth } from '../core/reauth';
import { SessionStore } from '../core/session';

interface SessionItem { id: string; createdAt: string; lastSeenAt: string; ipAddress?: string; userAgent?: string; current: boolean; tenantName?: string; }

/** Perfil de seguridad del usuario: sesiones, segundo factor y contraseña. */
@Component({
  imports: [FormsModule, DatePipe, RouterLink],
  template: `
    <h1>Mi seguridad</h1>
    <p class="lead">{{ store.me()?.user?.email }}</p>
    @if (message()) { <div class="alert ok" role="status">{{ message() }}</div> }
    @if (error()) { <div class="alert error" role="alert">{{ error() }}</div> }

    <section class="card mt">
      <h2>Verificación en dos pasos</h2>
      @if (store.me()?.mfa?.enabled) {
        <p><span class="badge">Activa</span></p>
        <div class="row">
          <button class="btn secondary" type="button" (click)="regenerate()">Generar nuevos códigos de recuperación</button>
          @if (!store.me()?.mfa?.required) { <button class="btn danger" type="button" (click)="disableMfa()">Desactivar</button> }
        </div>
        @if (codes().length) { <code class="mt">{{ codes().join('\\n') }}</code> }
      } @else {
        <p class="muted">Protege tu cuenta con una aplicación autenticadora.</p>
        <a class="btn" routerLink="/seguridad/mfa">Activar</a>
      }
    </section>

    @if (store.me()?.user?.hasPassword) {
      <section class="card mt">
        <h2>Cambiar contraseña</h2>
        <form class="stack" (ngSubmit)="changePassword()">
          <label>Contraseña actual <input name="current" type="password" autocomplete="current-password" required [(ngModel)]="current" /></label>
          <label>Contraseña nueva <input name="next" type="password" autocomplete="new-password" required [minlength]="store.me()?.policy?.passwordMinLength ?? 15" [(ngModel)]="next" /></label>
          <span class="muted">Mínimo {{ store.me()?.policy?.passwordMinLength }} caracteres. Se cerrarán tus otras sesiones.</span>
          <div><button class="btn" type="submit">Guardar</button></div>
        </form>
      </section>
    }

    <section class="card mt">
      <div class="row"><h2 class="grow">Sesiones activas</h2><button class="btn secondary" type="button" (click)="logoutAll()">Cerrar todas</button></div>
      <div class="table-wrap">
        <table>
          <thead><tr><th>Inicio</th><th>Última actividad</th><th>Origen</th><th>Organización</th><th></th></tr></thead>
          <tbody>
            @for (s of sessions(); track s.id) {
              <tr>
                <td>{{ s.createdAt | date: 'short' }}</td><td>{{ s.lastSeenAt | date: 'short' }}</td>
                <td>{{ s.ipAddress }}<div class="muted">{{ s.userAgent }}</div></td><td>{{ s.tenantName }}</td>
                <td>@if (s.current) { <span class="badge">Esta sesión</span> } @else { <button class="btn link" type="button" (click)="revoke(s.id)">Cerrar</button> }</td>
              </tr>
            }
          </tbody>
        </table>
      </div>
    </section>
  `,
})
export class ProfilePage {
  protected readonly store = inject(SessionStore);
  private readonly api = inject(Api);
  private readonly reauth = inject(Reauth);
  private readonly router = inject(Router);
  readonly sessions = signal<SessionItem[]>([]);
  readonly codes = signal<string[]>([]);
  readonly message = signal('');
  readonly error = signal('');
  current = '';
  next = '';

  constructor() { void this.load(); }

  async load(): Promise<void> {
    try { this.sessions.set(await this.api.get<SessionItem[]>('/api/v1/me/sessions')); } catch (e) { this.error.set(problemMessage(e)); }
  }

  private async act(action: () => Promise<unknown>, ok: string): Promise<void> {
    this.message.set('');
    this.error.set('');
    try { await action(); this.message.set(ok); } catch (e) { this.error.set(problemMessage(e)); }
  }

  regenerate(): Promise<void> {
    return this.act(async () => {
      const r = await this.reauth.run(() => this.api.post<{ recoveryCodes: string[] }>('/api/v1/me/mfa/recovery-codes'));
      this.codes.set(r.recoveryCodes);
    }, 'Códigos generados. Los anteriores dejaron de servir.');
  }

  disableMfa(): Promise<void> {
    return this.act(async () => { await this.reauth.run(() => this.api.delete('/api/v1/me/mfa')); await this.store.refresh(); }, 'Segundo factor desactivado.');
  }

  changePassword(): Promise<void> {
    return this.act(async () => {
      await this.api.post('/api/v1/me/password', { currentPassword: this.current, newPassword: this.next });
      this.current = ''; this.next = '';
      await this.load();
    }, 'Contraseña actualizada.');
  }

  revoke(id: string): Promise<void> {
    return this.act(async () => { await this.api.delete(`/api/v1/me/sessions/${id}`); await this.load(); }, 'Sesión cerrada.');
  }

  async logoutAll(): Promise<void> {
    await this.store.logout(true);
    await this.router.navigateByUrl('/login');
  }
}
