import { Routes } from '@angular/router';
import { permissionGuard, sessionGuard } from './core/guards';

export const routes: Routes = [
  { path: 'login', title: 'Iniciar sesión · Studio Portal', loadComponent: () => import('./auth/login').then((m) => m.LoginPage) },
  { path: 'recuperar', title: 'Recuperar acceso · Studio Portal', loadComponent: () => import('./auth/recovery').then((m) => m.RecoveryPage) },
  { path: 'invitacion', title: 'Invitación · Studio Portal', loadComponent: () => import('./auth/invitation').then((m) => m.InvitationPage) },
  { path: 'instalacion', title: 'Instalación · Studio Portal', loadComponent: () => import('./auth/setup').then((m) => m.SetupPage) },
  { path: 'organizacion', title: 'Organización · Studio Portal', loadComponent: () => import('./auth/organization').then((m) => m.OrganizationPage) },
  { path: 'seguridad/mfa', title: 'Verificación en dos pasos · Studio Portal', loadComponent: () => import('./auth/mfa-setup').then((m) => m.MfaSetupPage) },
  {
    path: '',
    canActivate: [sessionGuard],
    loadComponent: () => import('./shell/shell').then((m) => m.Shell),
    children: [
      { path: '', pathMatch: 'full', redirectTo: 'inicio' },
      { path: 'inicio', title: 'Inicio · Studio Portal', loadComponent: () => import('./pages/home').then((m) => m.HomePage) },
      { path: 'tareas', title: 'Mis tareas · Studio Portal', loadComponent: () => import('./pages/tasks').then((m) => m.TasksPage) },
      { path: 'herramientas', title: 'Herramientas · Studio Portal', loadComponent: () => import('./pages/tools').then((m) => m.ToolsPage) },
      { path: 'perfil', title: 'Mi seguridad · Studio Portal', loadComponent: () => import('./pages/profile').then((m) => m.ProfilePage) },
      { path: 'admin/miembros', title: 'Usuarios · Studio Portal', canActivate: [permissionGuard((s) => s.has('portal.users.manage'))], loadComponent: () => import('./admin/members').then((m) => m.MembersPage) },
      { path: 'admin/roles', title: 'Roles y permisos · Studio Portal', canActivate: [permissionGuard((s) => s.has('portal.roles.manage'))], loadComponent: () => import('./admin/roles').then((m) => m.RolesPage) },
      { path: 'admin/publicaciones', canActivate: [permissionGuard((s) => s.has('portal.publications.manage'))], loadComponent: () => import('./admin/publications').then((m) => m.PublicationsPage) },
      { path: 'admin/seguridad', canActivate: [permissionGuard((s) => s.has('portal.security.manage'))], loadComponent: () => import('./admin/security').then((m) => m.SecurityPage) },
      { path: 'admin/auditoria', canActivate: [permissionGuard((s) => s.has('portal.audit.read'))], loadComponent: () => import('./admin/audit').then((m) => m.AuditPageComponent), data: { scope: 'admin' } },
      { path: 'plataforma/organizaciones', canActivate: [permissionGuard((s) => s.isPlatformAdmin())], loadComponent: () => import('./admin/platform-tenants').then((m) => m.PlatformTenantsPage) },
      { path: 'plataforma/apariencia', title: 'Apariencia · Studio Portal', canActivate: [permissionGuard((s) => s.platform().has('portal.platform.catalog.manage'))], loadComponent: () => import('./admin/appearance').then((m) => m.AppearancePage) },
      { path: 'plataforma/auditoria', canActivate: [permissionGuard((s) => s.isPlatformAdmin())], loadComponent: () => import('./admin/audit').then((m) => m.AuditPageComponent), data: { scope: 'platform' } },
    ],
  },
  { path: '**', redirectTo: 'inicio' },
];
