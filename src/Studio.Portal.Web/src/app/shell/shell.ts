import { Component, HostListener, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { Api, problemMessage } from '../core/api';
import { Reauth } from '../core/reauth';
import { SessionStore } from '../core/session';

const MENU_KEY = 'portal.menu';

/** Marco de la aplicación con barra lateral (patrón app-shell de SAC). */
@Component({
  imports: [RouterOutlet, RouterLink, RouterLinkActive, FormsModule],
  template: `
    <a class="skip" href="#contenido">Saltar al contenido</a>
    <div class="app-shell" [class.compact]="compact()">
      <aside id="menu-lateral" class="sidebar" aria-label="Menú lateral">
        <div class="side-head">
          <a class="brand" routerLink="/inicio" (click)="closeMobile()" aria-label="Studio Portal · Inicio"><span aria-hidden="true">S</span><strong>Studio<em>Portal</em></strong></a>
          <button class="hide" type="button" (click)="toggleMenu()" [attr.title]="menuAction()" [attr.aria-label]="menuAction()" [attr.aria-expanded]="menuExpanded()" aria-controls="menu-lateral">{{ compact() ? '»' : '«' }}</button>
        </div>
        <nav aria-label="Navegación principal">
          <small>GENERAL</small>
          <a routerLink="/inicio" routerLinkActive="active" ariaCurrentWhenActive="page" [attr.title]="compact() ? 'Inicio' : null" (click)="closeMobile()"><i class="fa-solid fa-house" aria-hidden="true"></i><span class="nav-label">Inicio</span></a>
          <a routerLink="/tareas" routerLinkActive="active" ariaCurrentWhenActive="page" [attr.title]="compact() ? 'Mis tareas' : null" (click)="closeMobile()"><i class="fa-solid fa-list-check" aria-hidden="true"></i><span class="nav-label">Mis tareas</span></a>
          <a routerLink="/herramientas" routerLinkActive="active" ariaCurrentWhenActive="page" [attr.title]="compact() ? 'Herramientas' : null" (click)="closeMobile()"><i class="fa-solid fa-toolbox" aria-hidden="true"></i><span class="nav-label">Herramientas</span></a>
          @if (store.isTenantAdmin()) {
            <small>ADMINISTRACIÓN</small>
            @if (store.has('portal.users.manage')) { <a routerLink="/admin/miembros" routerLinkActive="active" ariaCurrentWhenActive="page" [attr.title]="compact() ? 'Usuarios' : null" (click)="closeMobile()"><i class="fa-solid fa-users" aria-hidden="true"></i><span class="nav-label">Usuarios</span></a> }
            @if (store.has('portal.roles.manage')) { <a routerLink="/admin/roles" routerLinkActive="active" ariaCurrentWhenActive="page" [attr.title]="compact() ? 'Roles y permisos' : null" (click)="closeMobile()"><i class="fa-solid fa-key" aria-hidden="true"></i><span class="nav-label">Roles y permisos</span></a> }
            @if (store.has('portal.publications.manage')) { <a routerLink="/admin/publicaciones" routerLinkActive="active" ariaCurrentWhenActive="page" [attr.title]="compact() ? 'Publicaciones' : null" (click)="closeMobile()"><i class="fa-solid fa-layer-group" aria-hidden="true"></i><span class="nav-label">Publicaciones</span></a> }
            @if (store.has('portal.security.manage')) { <a routerLink="/admin/seguridad" routerLinkActive="active" ariaCurrentWhenActive="page" [attr.title]="compact() ? 'Centro de seguridad' : null" (click)="closeMobile()"><i class="fa-solid fa-shield-halved" aria-hidden="true"></i><span class="nav-label">Centro de seguridad</span></a> }
            @if (store.has('portal.audit.read')) { <a routerLink="/admin/auditoria" routerLinkActive="active" ariaCurrentWhenActive="page" [attr.title]="compact() ? 'Auditoría' : null" (click)="closeMobile()"><i class="fa-solid fa-clipboard-list" aria-hidden="true"></i><span class="nav-label">Auditoría</span></a> }
          } @else if (store.isPlatformAdmin()) {
            <small>ADMINISTRACIÓN</small>
            <p class="hint">Usuarios, roles, permisos y grupos se administran dentro de una organización.
              @if (!store.me()?.activeTenant) { Crea una en <a routerLink="/plataforma/organizaciones" (click)="closeMobile()">Organizaciones</a> e invítate como administrador. }
              @else { Tu cuenta no es administradora de {{ store.me()?.activeTenant?.name }}. }
            </p>
          }
          @if (store.isPlatformAdmin()) {
            <small>PLATAFORMA</small>
            <a routerLink="/plataforma/organizaciones" routerLinkActive="active" ariaCurrentWhenActive="page" [attr.title]="compact() ? 'Organizaciones' : null" (click)="closeMobile()"><i class="fa-solid fa-building" aria-hidden="true"></i><span class="nav-label">Organizaciones</span></a>
            @if (store.platform().has('portal.platform.catalog.manage')) {
              <a routerLink="/plataforma/apariencia" routerLinkActive="active" ariaCurrentWhenActive="page" [attr.title]="compact() ? 'Apariencia' : null" (click)="closeMobile()"><i class="fa-solid fa-palette" aria-hidden="true"></i><span class="nav-label">Apariencia</span></a>
            }
            <a routerLink="/plataforma/auditoria" routerLinkActive="active" ariaCurrentWhenActive="page" [attr.title]="compact() ? 'Auditoría global' : null" (click)="closeMobile()"><i class="fa-solid fa-globe" aria-hidden="true"></i><span class="nav-label">Auditoría global</span></a>
          }
          <small>MI CUENTA</small>
          <a routerLink="/perfil" routerLinkActive="active" ariaCurrentWhenActive="page" [attr.title]="compact() ? 'Mi seguridad' : null" (click)="closeMobile()"><i class="fa-solid fa-user-shield" aria-hidden="true"></i><span class="nav-label">Mi seguridad</span></a>
        </nav>
        <div class="sidebar-foot"><span></span><div><strong>{{ store.me()?.activeTenant?.name ?? 'Studio Portal' }}</strong><small>{{ store.me()?.activeTenant ? 'Organización activa' : 'Sin organización activa' }}</small></div></div>
      </aside>
      @if (mobileOpen()) { <button class="backdrop" type="button" aria-label="Cerrar menú" (click)="mobileOpen.set(false)"></button> }
      <section class="main-panel">
        <header class="topbar">
          <button class="menu" type="button" (click)="toggleMenu()" [attr.title]="menuAction()"
            [attr.aria-label]="menuAction()" [attr.aria-expanded]="menuExpanded()" aria-controls="menu-lateral">☰</button>
          <div class="context">
            <span class="context-icon" aria-hidden="true">{{ initialOf(store.me()?.activeTenant?.name ?? 'Studio Portal') }}</span>
            <span>
              <small>ORGANIZACIÓN</small>
              @if ((store.me()?.tenants?.length ?? 0) > 1) {
                <label class="tenant"><span class="sr-only">Organización activa</span>
                  <select [ngModel]="store.me()?.activeTenant?.key" (ngModelChange)="switchTenant($event)">
                    @for (t of store.me()?.tenants ?? []; track t.key) { <option [value]="t.key">{{ t.name }}</option> }
                  </select>
                </label>
              } @else {
                <strong>{{ store.me()?.activeTenant?.name ?? 'Sin organización' }}</strong>
              }
            </span>
          </div>
          <div class="actions">
            <a routerLink="/perfil" class="user-copy"><strong>{{ store.me()?.user?.displayName }}</strong><small>{{ roleLabel() }}</small></a>
            <span class="avatar" aria-hidden="true">{{ initials() }}</span>
            <span class="divider"></span>
            <button class="logout" type="button" title="Cerrar sesión" aria-label="Cerrar sesión" (click)="logout()">↪</button>
          </div>
        </header>
        @if (error()) { <div class="alert error page-alert" role="alert">{{ error() }}</div> }
        <main id="contenido" class="content" tabindex="-1"><router-outlet /></main>
      </section>
    </div>

    @if (reauth.open()) {
      <div class="dialog-backdrop">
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
    :host { display: block; min-height: 100vh; }
    .skip { position: absolute; left: -999px; } .skip:focus { left: 8px; top: 8px; z-index: 40; background: var(--surface); padding: 8px; }
    .app-shell {
      --sidebar-width: 270px;
      min-height: 100vh;
      background: var(--bg);
    }
    .app-shell.compact { --sidebar-width: 76px; }

    /* Menú lateral: mismo patrón visual que el app-shell de SAC Web IA. */
    .sidebar { position: fixed; inset: 0 auto 0 0; z-index: 30; width: var(--sidebar-width); display: flex; flex-direction: column; padding: 28px 20px 20px;
      overflow: hidden auto; color: #d8dbe5; background: var(--navy); transition: width 0.2s ease; }
    .side-head { display: flex; align-items: center; justify-content: space-between; gap: 8px; }
    .brand { display: flex; align-items: center; gap: 12px; padding: 0 8px; color: var(--on-primary); text-decoration: none; font-size: 20px; }
    .brand > span { width: 42px; height: 42px; border-radius: 13px; display: grid; place-items: center; background: var(--primary);
      font-family: Georgia, serif; font-weight: 800; box-shadow: 0 8px 22px #10152680; }
    .brand strong { font-weight: 800; } .brand em { color: var(--sidebar-accent); font-style: normal; }
    .hide { width: 30px; height: 30px; border: 1px solid var(--sidebar-line); border-radius: 8px; background: transparent; color: var(--sidebar-text); cursor: pointer; font-size: 16px; line-height: 1; }
    .hide:hover { color: var(--on-primary); background: var(--sidebar-active); }
    nav { display: flex; flex-direction: column; margin-top: 36px; flex: 1; }
    nav small { padding: 0 12px 9px; margin-top: 25px; color: #777f98; font-size: 10px; font-weight: 800; letter-spacing: 1.4px; }
    nav small:first-child { margin-top: 0; }
    nav > a { display: flex; align-items: center; gap: 12px; margin-bottom: 5px; padding: 11px 13px; border-radius: 11px; color: var(--sidebar-text);
      text-decoration: none; font-size: 13px; font-weight: 600; }
    nav > a i { flex: 0 0 20px; width: 20px; text-align: center; font-size: 16px; font-style: normal; }
    nav > a:hover, nav > a.active { color: var(--on-primary); background: var(--sidebar-active); }
    nav > a.active { box-shadow: inset 3px 0 var(--sidebar-accent); }
    .hint { margin: 0 4px 6px; padding: 10px 12px; border: 1px dashed var(--sidebar-line); border-radius: 11px; color: var(--sidebar-text); font-size: 12px; line-height: 1.45; }
    .hint a { color: var(--sidebar-accent); }
    .sidebar-foot { margin-top: 24px; padding: 16px 8px 0; border-top: 1px solid var(--sidebar-line); display: flex; gap: 10px; align-items: center; }
    .sidebar-foot > span { flex: none; width: 8px; height: 8px; border-radius: 50%; background: var(--success); box-shadow: 0 0 0 4px #19875425; }
    .sidebar-foot strong, .sidebar-foot small { display: block; font-size: 11px; }
    .sidebar-foot small { margin-top: 3px; color: #858b9d; }

    .main-panel { min-height: 100vh; margin-left: var(--sidebar-width); transition: margin-left 0.2s ease; }
    .compact .sidebar { padding-inline: clamp(6px, 1.2vw, 12px); }
    .compact .side-head { flex-direction: column; justify-content: center; gap: 12px; }
    .compact .brand { padding: 0; }
    .compact .brand strong, .compact nav small, .compact .hint, .compact .sidebar-foot { display: none; }
    .compact nav { margin-top: 24px; }
    .compact nav > a { justify-content: center; min-height: 44px; padding: 10px 0; }
    .compact .nav-label { position: absolute; width: 1px; height: 1px; overflow: hidden; clip-path: inset(50%); white-space: nowrap; }

    /* Barra superior: contexto de organización, usuario y salida (patrón app-header de SAC Web IA). */
    .topbar { position: sticky; top: 0; z-index: 20; min-height: 72px; padding: 12px clamp(18px, 3vw, 42px); display: flex; align-items: center; gap: 14px;
      border-bottom: 1px solid var(--border); background: var(--surface); backdrop-filter: blur(12px); box-shadow: 0 4px 20px #22294408; }
    .menu, .logout { flex: none; width: 36px; height: 36px; border: 1px solid var(--border); border-radius: 8px; background: var(--surface); color: var(--navy); cursor: pointer; font-size: 17px; }
    .menu:hover, .logout:hover { color: var(--primary); border-color: #b8d3e7; }
    .context { display: flex; align-items: center; gap: 11px; color: var(--navy); min-width: 0; }
    .context-icon { flex: none; width: 36px; height: 36px; border-radius: 10px; display: grid; place-items: center; background: var(--primary); color: var(--on-primary);
      font-family: Georgia, serif; font-weight: 800; }
    .context small, .context strong { display: block; }
    .context small { color: var(--muted); font-size: 9px; font-weight: 800; letter-spacing: 1.2px; margin-bottom: 3px; }
    .context strong { font-size: 13px; }
    .tenant select { min-width: 220px; padding: 4px 8px; }
    .actions { margin-left: auto; display: flex; align-items: center; gap: 12px; }
    .user-copy { text-align: right; text-decoration: none; }
    .user-copy strong, .user-copy small { display: block; }
    .user-copy strong { font-size: 12px; color: var(--navy); } .user-copy small { font-size: 10px; color: var(--muted); margin-top: 2px; }
    .avatar { width: 34px; height: 34px; border-radius: 50%; display: grid; place-items: center; background: var(--info-bg); color: var(--primary); font-size: 11px; font-weight: 800; }
    .divider { height: 28px; width: 1px; background: var(--border); }
    .page-alert { margin: 16px clamp(18px, 3vw, 42px) 0; }
    .content { padding: var(--content-padding); inline-size: 100%; min-inline-size: 0; outline: none; }
    .backdrop { position: fixed; inset: 0; z-index: 25; border: 0; background: #10142280; }
    .dialog-backdrop { position: fixed; inset: 0; background: rgba(16, 24, 40, 0.45); display: grid; place-items: center; padding: 16px; z-index: 50; }
    .dialog { width: 100%; max-width: 400px; }
    @media (max-width: 991px) {
      .app-shell.compact { --sidebar-width: 56px; }
      .main-panel { margin-left: 56px; }
    }
    @media (max-width: 640px) {
      .topbar { gap: 8px; padding-inline: 10px; }
      .topbar .actions { gap: 8px; }
      .user-copy, .divider, .avatar, .context-icon, .context small { display: none; }
      .tenant select { min-width: 0; max-width: 125px; }
    }
    @media (prefers-reduced-motion: reduce) { .sidebar, .main-panel { transition: none; } }
  `,
})
export class Shell {
  protected readonly store = inject(SessionStore);
  protected readonly reauth = inject(Reauth);
  private readonly api = inject(Api);
  private readonly router = inject(Router);
  private readonly mobile = typeof window !== 'undefined' ? window.matchMedia('(max-width: 991px)') : null;
  protected readonly isMobile = signal(this.mobile?.matches ?? false);
  /** Preferencia de menú compacto, compatible con el valor guardado anteriormente. */
  readonly collapsed = signal(localStorage.getItem(MENU_KEY) === 'oculto');
  /** Menú desplegado como panel en pantallas angostas. */
  readonly mobileOpen = signal(false);
  readonly compact = computed(() => this.isMobile() ? !this.mobileOpen() : this.collapsed());
  readonly menuExpanded = computed(() => !this.compact());
  readonly menuAction = computed(() => this.compact() ? 'Expandir menú lateral' : 'Contraer menú lateral');
  readonly roleLabel = computed(() =>
    this.store.isPlatformAdmin() ? 'Administrador de plataforma' : this.store.isTenantAdmin() ? 'Administrador de la organización' : 'Usuario');
  readonly initials = computed(() => (this.store.me()?.user?.displayName ?? 'U').split(/\s+/).filter(Boolean).slice(0, 2).map((x) => x[0]).join('').toUpperCase());

  constructor() {
    this.mobile?.addEventListener('change', (e) => { this.isMobile.set(e.matches); this.mobileOpen.set(false); });
  }

  toggleMenu(): void {
    if (this.isMobile()) { this.mobileOpen.update((v) => !v); return; }
    const next = !this.collapsed();
    this.collapsed.set(next);
    localStorage.setItem(MENU_KEY, next ? 'oculto' : 'visible');
  }

  closeMobile(): void { this.mobileOpen.set(false); }

  @HostListener('document:keydown.escape') onEscape(): void { this.mobileOpen.set(false); }

  initialOf(name: string): string { return name.trim().charAt(0).toUpperCase() || 'S'; }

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
