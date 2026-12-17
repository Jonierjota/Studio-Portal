import { Component, inject } from '@angular/core';
import { RouterLink, RouterLinkActive } from '@angular/router';
import { SessionStore } from '../core/session';

@Component({
  selector: 'app-admin-navigation',
  imports: [RouterLink, RouterLinkActive],
  template: `
    <nav aria-label="Administración">
      @if (store.isPlatformAdmin()) {
        <a routerLink="/plataforma/organizaciones" routerLinkActive="active" ariaCurrentWhenActive="page">Organizaciones</a>
      }
      @if (store.platform().has('portal.platform.catalog.manage')) {
        <a routerLink="/plataforma/apariencia" routerLinkActive="active" ariaCurrentWhenActive="page">Apariencia</a>
      }
      @if (store.has('portal.users.manage')) {
        <a routerLink="/admin/miembros" routerLinkActive="active" ariaCurrentWhenActive="page">Usuarios</a>
      }
      @if (store.has('portal.roles.manage')) {
        <a routerLink="/admin/roles" routerLinkActive="active" ariaCurrentWhenActive="page">Roles y permisos</a>
      }
    </nav>
  `,
  styles: `
    nav { display: flex; flex-wrap: wrap; gap: 6px; margin: 16px 0; border-bottom: 1px solid var(--border); }
    a { padding: 9px 14px; border-bottom: 2px solid transparent; text-decoration: none; font-weight: 600; }
    a:hover { background: var(--info-bg); }
    a.active { border-bottom-color: var(--primary); }
  `,
})
export class AdminNavigation {
  protected readonly store = inject(SessionStore);
}
