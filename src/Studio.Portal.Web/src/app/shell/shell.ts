import { Component, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { Api, problemMessage } from '../core/api';
import { Reauth } from '../core/reauth';
import { SessionStore } from '../core/session';

/** Marco de la aplicación con barra lateral (patrón app-shell de SAC). */
@Component({
  imports: [RouterOutlet, RouterLink, RouterLinkActive, FormsModule],
  template: `
    <a class="skip" href="#contenido">Saltar al contenido</a>
    <div class="shell" [class.open]="menuOpen()">
      <nav class="side" aria-label="Navegación principal">
        <div class="logo">Studio <strong>Portal</strong></div>
        <a routerLink="/inicio" routerLinkActive="active" (click)="menuOpen.set(false)">Inicio</a>
        <a routerLink="/tareas" routerLinkActive="active" (click)="menuOpen.set(false)">Mis tareas</a>
        <a routerLink="/herramientas" routerLinkActive="active" (click)="menuOpen.set(false)">Herramientas</a>
        @if (store.isTenantAdmin()) {
          <span class="section">Administración</span>
          @if (store.has('portal.users.manage')) { <a routerLink="/admin/miembros" routerLinkActive="active">Usuarios</a> }
          @if (store.has('portal.roles.manage')) { <a routerLink="/admin/roles" routerLinkActive="active">Roles y permisos</a> }
          @if (store.has('portal.publications.manage')) { <a routerLink="/admin/publicaciones" routerLinkActive="active">Publicaciones</a> }
          @if (store.has('portal.security.manage')) { <a routerLink="/admin/seguridad" routerLinkActive="active">Centro de seguridad</a> }
          @if (store.has('portal.audit.read')) { <a routerLink="/admin/auditoria" routerLinkActive="active">Auditoría</a> }
        }
        @if (store.isPlatformAdmin()) {
          <span class="section">Plataforma</span>
          <a routerLink="/plataforma/organizaciones" routerLinkActive="active">Organizaciones</a>
          <a routerLink="/plataforma/auditoria" routerLinkActive="active">Auditoría global</a>
        }
      </nav>
      <div class="main">
        <header class="top">
          <button class="btn secondary menu" type="button" (click)="menuOpen.set(!menuOpen())" aria-label="Abrir menú">☰</button>
          @if ((store.me()?.tenants?.length ?? 0) > 1) {
            <label class="tenant"><span class="sr-only">Organización activa</span>
              <select [ngModel]="store.me()?.activeTenant?.key" (ngModelChange)="switchTenant($event)">
                @for (t of store.me()?.tenants ?? []; track t.key) { <option [value]="t.key">{{ t.name }}</option> }
              </select>
            </label>
          } @else {
            <strong class="tenant">{{ store.me()?.activeTenant?.name }}</strong>
          }
          <span class="grow"></span>
          <a routerLink="/perfil" class="user">{{ store.me()?.user?.displayName }}</a>
          <button class="btn secondary" type="button" (click)="logout()">Salir</button>
        </header>
        @if (error()) { <div class="alert error" role="alert">{{ error() }}</div> }
        <main id="contenido" class="content" tabindex="-1"><router-outlet /></main>
      </div>
    </div>

    @if (reauth.open()) {
      <div class="backdrop">
        <form class="card dialog stack" role="dialog" aria-modal="true" aria-labelledby="reauth-title" (ngSubmit)="confirmReauth()">
          <h2 id="reauth-title">Confirma tu identidad</h2>
          <p class="muted">Esta acción es sensible. Ingresa de nuevo tus credenciales.</p>
          @if (reauthError()) { <div class="alert error" role="alert">{{ reauthError() }}</div> }
          @if (store.me()?.user?.hasPassword) {
            <label>Contraseña <input name="password" type="password" autocomplete="current-password" [(ngModel)]="password" autofocus /></label>
          }
          @if (store.me()?.mfa?.enabled) {
            <label>Código de verificación <input name="code" inputmode="numeric" autocomplete="one-time-code" maxlength="6" [(ngModel)]="code" /></label>
          }
          <div class="row">
            <button class="btn" type="submit">Confirmar</button>
            <button class="btn secondary" type="button" (click)="reauth.close(false)">Cancelar</button>
          </div>
        </form>
      </div>
    }
  `,
  styles: `
    .skip { position: absolute; left: -999px; } .skip:focus { left: 8px; top: 8px; z-index: 10; background: #fff; padding: 8px; }
    .shell { display: grid; grid-template-columns: 240px 1fr; min-height: 100vh; }
    .side { background: var(--navy); color: #fff; padding: 20px 12px; display: flex; flex-direction: column; gap: 2px; }
    .logo { font-size: 20px; padding: 4px 12px 20px; }
    .side a { color: #c9cfe0; text-decoration: none; padding: 9px 12px; border-radius: 6px; }
    .side a:hover, .side a.active { background: rgba(255, 255, 255, 0.1); color: #fff; }
    .section { font-size: 11px; text-transform: uppercase; letter-spacing: 0.06em; color: #8c93ab; padding: 16px 12px 6px; }
    .top { display: flex; align-items: center; gap: 12px; padding: 12px 24px; background: #fff; border-bottom: 1px solid var(--border); }
    .tenant select { min-width: 220px; }
    .user { text-decoration: none; font-weight: 500; }
    .content { padding: 24px; max-width: 1200px; outline: none; }
    .menu { display: none; }
    .backdrop { position: fixed; inset: 0; background: rgba(16, 24, 40, 0.45); display: grid; place-items: center; padding: 16px; z-index: 20; }
    .dialog { width: 100%; max-width: 400px; }
    @media (max-width: 860px) {
      .shell { grid-template-columns: 1fr; }
      .side { display: none; }
      .shell.open .side { display: flex; position: fixed; inset: 0 30% 0 0; z-index: 15; }
      .menu { display: inline-flex; }
    }
  `,
})
export class Shell {
  protected readonly store = inject(SessionStore);
  protected readonly reauth = inject(Reauth);
  private readonly api = inject(Api);
  private readonly router = inject(Router);
  readonly menuOpen = signal(false);
  readonly error = signal('');
  readonly reauthError = signal('');
  password = '';
  code = '';

  async switchTenant(key: string): Promise<void> {
    this.error.set('');
    try {
      await this.api.post('/api/v1/auth/switch-tenant', { tenantKey: key });
      // Recarga completa: ningún dato del contexto anterior queda en memoria del navegador.
      window.location.assign('/inicio');
    } catch (e) { this.error.set(problemMessage(e)); await this.store.refresh(); }
  }

  async logout(): Promise<void> {
    await this.store.logout();
    await this.router.navigateByUrl('/login');
  }

  async confirmReauth(): Promise<void> {
    this.reauthError.set('');
    try {
      await this.reauth.confirm(this.password, this.code);
    } catch (e) { this.reauthError.set(problemMessage(e)); } finally { this.password = ''; this.code = ''; }
  }
}
