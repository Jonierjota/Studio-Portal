import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Api, problemMessage } from '../core/api';
import { Reauth } from '../core/reauth';
import { SessionStore } from '../core/session';
import { Pager, initials, pageOf, scopeLabels } from './paging';
import { AdminNavigation } from './admin-navigation';

interface Assignment { id: string; roleId: string; roleKey: string; roleName: string; scopeType: string; scopeKey: string; groupName?: string | null; }
interface Member {
  membershipId: string; userId: string; email: string; displayName: string; status: string; userStatus: string; mfaEnabled: boolean; locked: boolean;
  assignments: Assignment[]; groups: string[];
}
interface Role { id: string; key: string; name: string; description?: string; isActive: boolean; permissions: string[]; }
interface Permission { code: string; name: string; productKey?: string; isAdministrative: boolean; productEnabled: boolean; }
interface Grant { permission: string; roleKey: string; roleName: string; via: string; scopeType: string; scopeKey: string; }
interface Access { userId: string; email: string; grants: Grant[]; check: { allowed: boolean; reason: string; sources: string[] } | null; }

type Dialog = 'create' | 'edit' | 'roles' | 'access' | null;

/** Usuarios de la organización: alta por invitación, roles, estado y acceso efectivo (equivalente a la pestaña Usuarios de SAC). */
@Component({
  host: { class: 'admin-page' },
  imports: [FormsModule, Pager, AdminNavigation],
  template: `
    <div class="page-head">
      <div><h1>Usuarios</h1><p>Personas de la organización, sus roles y su estado. Nadie puede cambiar sus propios privilegios.</p></div>
      <div class="row">
        <button class="btn secondary" type="button" (click)="load()"><i class="fa-solid fa-arrows-rotate" aria-hidden="true"></i> Actualizar</button>
        <button class="btn" type="button" (click)="openCreate()"><i class="fa-solid fa-user-plus" aria-hidden="true"></i> Crear usuario</button>
      </div>
    </div>
    <app-admin-navigation />
    @if (message()) { <div class="alert ok" role="status">{{ message() }}</div> }
    @if (error()) { <div class="alert error" role="alert">{{ error() }}</div> }

    <article class="panel mt">
      <div class="panel-title"><div><h2>Usuarios</h2><span>{{ filtered().length }} de {{ members().length }} registros</span></div></div>
      <div class="filters">
        <input type="search" placeholder="Buscar por nombre o correo…" aria-label="Buscar" [ngModel]="search()" (ngModelChange)="search.set($event); page.set(1)" />
        <select aria-label="Estado" [ngModel]="status()" (ngModelChange)="status.set($event); page.set(1)">
          <option value="">Todos los estados</option><option value="Active">Activo</option><option value="Invited">Invitado</option><option value="Suspended">Suspendido</option>
        </select>
        <select aria-label="Rol" [ngModel]="roleFilter()" (ngModelChange)="roleFilter.set($event); page.set(1)">
          <option value="">Todos los roles</option>
          @for (r of roles(); track r.id) { <option [value]="r.id">{{ r.name }}</option> }
          <option value="none">Sin roles</option>
        </select>
      </div>
      <div class="table-wrap">
        <table>
          <thead><tr><th>Usuario</th><th>Estado</th><th>Roles</th><th>Grupos</th><th></th></tr></thead>
          <tbody>
            @for (m of paged(); track m.membershipId) {
              <tr>
                <td>
                  <div class="person"><span aria-hidden="true">{{ initials(m.displayName) }}</span>
                    <div><strong>{{ m.displayName }}</strong><small>{{ m.email }}</small>
                      @if (m.mfaEnabled) { <span class="badge">MFA</span> } @if (m.locked) { <span class="badge off">Bloqueado</span> }
                      @if (isSelf(m)) { <span class="badge">Tú</span> }
                    </div>
                  </div>
                </td>
                <td><span class="badge" [class.off]="m.status !== 'Active'">{{ statusLabel(m.status) }}</span></td>
                <td>
                  <div class="chips">
                    @for (a of m.assignments; track a.id) {
                      <span [class.scoped]="a.scopeType !== 'Tenant'" [class.inherited]="!!a.groupName" [title]="describe(a)">{{ a.roleName }}{{ a.scopeType !== 'Tenant' ? ' · ' + a.scopeKey : '' }}{{ a.groupName ? ' (grupo)' : '' }}</span>
                    } @empty { <small class="muted">Sin roles</small> }
                  </div>
                </td>
                <td><div class="chips">@for (g of m.groups; track g) { <span class="inherited">{{ g }}</span> } @empty { <small class="muted">—</small> }</div></td>
                <td>
                  <div class="actions">
                    @if (canRoles() && !isSelf(m)) { <button class="btn secondary sm" type="button" (click)="openRoles(m)"><i class="fa-solid fa-key" aria-hidden="true"></i> Roles</button> }
                    <button class="btn secondary sm" type="button" (click)="openAccess(m)"><i class="fa-solid fa-shield-halved" aria-hidden="true"></i> Acceso</button>
                    <button class="btn secondary sm" type="button" (click)="openEdit(m)"><i class="fa-solid fa-pen-to-square" aria-hidden="true"></i> Editar</button>
                    @if (!isSelf(m) && m.status === 'Active') { <button class="btn danger-outline sm" type="button" (click)="setStatus(m, 'Suspended')"><i class="fa-solid fa-ban" aria-hidden="true"></i> Suspender</button> }
                    @else if (!isSelf(m) && m.status === 'Suspended') { <button class="btn secondary sm" type="button" (click)="setStatus(m, 'Active')"><i class="fa-solid fa-circle-check" aria-hidden="true"></i> Activar</button> }
                    @else if (!isSelf(m)) { <button class="btn secondary sm" type="button" (click)="resend(m)"><i class="fa-solid fa-paper-plane" aria-hidden="true"></i> Reenviar invitación</button> }
                    @if (m.locked) { <button class="btn secondary sm" type="button" (click)="unlock(m)"><i class="fa-solid fa-unlock" aria-hidden="true"></i> Desbloquear</button> }
                    @if (!isSelf(m)) { <button class="btn danger-outline sm" type="button" (click)="remove(m)"><i class="fa-solid fa-user-minus" aria-hidden="true"></i> Retirar</button> }
                  </div>
                  @if (isSelf(m)) { <p class="muted action-note">Tus privilegios los cambia otro administrador.</p> }
                </td>
              </tr>
            } @empty { <tr><td colspan="5" class="empty">No se encontraron usuarios.</td></tr> }
          </tbody>
        </table>
      </div>
      <app-pager [total]="filtered().length" [(page)]="page" [(size)]="size" />
    </article>

    @if (dialog() === 'create') {
      <div class="modal-backdrop" (click)="close()">
        <form class="modal" role="dialog" aria-modal="true" aria-labelledby="create-title" (click)="$event.stopPropagation()" (ngSubmit)="create()">
          <header><h2 id="create-title">Crear usuario</h2><p>La persona recibe un enlace de un solo uso para definir su contraseña. El portal nunca muestra ni envía contraseñas.</p></header>
          <div class="body">
            @if (dialogError()) { <div class="alert error" role="alert">{{ dialogError() }}</div> }
            <label>Correo <input name="email" type="email" required autocomplete="off" [(ngModel)]="form.email" /></label>
            <label>Nombre completo <input name="name" [(ngModel)]="form.displayName" /></label>
            <fieldset class="group"><legend>Roles en toda la organización</legend>
              <div class="check-list">
                @for (r of activeRoles(); track r.id) {
                  <label><input type="checkbox" [checked]="form.roleKeys.includes(r.key)" (change)="toggleKey(r.key)" /><span>{{ r.name }}<small>{{ r.description }}</small></span></label>
                }
              </div>
            </fieldset>
          </div>
          <footer><button class="btn secondary" type="button" (click)="close()"><i class="fa-solid fa-xmark" aria-hidden="true"></i> Cancelar</button><button class="btn" type="submit" [disabled]="busy()"><i class="fa-solid fa-user-plus" aria-hidden="true"></i> Crear y enviar invitación</button></footer>
        </form>
      </div>
    }

    @if (dialog() === 'edit' && selected(); as m) {
      <div class="modal-backdrop" (click)="close()">
        <form class="modal" role="dialog" aria-modal="true" aria-labelledby="edit-title" (click)="$event.stopPropagation()" (ngSubmit)="saveEdit()">
          <header><h2 id="edit-title">Editar usuario</h2><p>{{ m.email }}</p></header>
          <div class="body">
            @if (dialogError()) { <div class="alert error" role="alert">{{ dialogError() }}</div> }
            <label>Nombre completo <input name="name" required [(ngModel)]="form.displayName" /></label>
            <p class="muted">El correo identifica la cuenta y no se cambia aquí. Si la persona pertenece a otras organizaciones, solo ella puede cambiar su nombre.</p>
          </div>
          <footer><button class="btn secondary" type="button" (click)="close()"><i class="fa-solid fa-xmark" aria-hidden="true"></i> Cancelar</button><button class="btn" type="submit" [disabled]="busy()"><i class="fa-solid fa-floppy-disk" aria-hidden="true"></i> Guardar</button></footer>
        </form>
      </div>
    }

    @if (dialog() === 'roles' && selected(); as m) {
      <div class="modal-backdrop" (click)="close()">
        <div class="modal wide" role="dialog" aria-modal="true" aria-labelledby="roles-title" (click)="$event.stopPropagation()">
          <header><h2 id="roles-title">Roles de {{ m.displayName }}</h2><p>Marca los roles que aplican en toda la organización. Solo puedes otorgar permisos administrativos que tú tienes.</p></header>
          <div class="body">
            @if (dialogError()) { <div class="alert error" role="alert">{{ dialogError() }}</div> }
            <div class="check-list">
              @for (r of roles(); track r.id) {
                <label><input type="checkbox" [checked]="selectedRoles().includes(r.id)" [disabled]="!r.isActive && !selectedRoles().includes(r.id)" (change)="toggleRole(r.id)" />
                  <span>{{ r.name }} @if (!r.isActive) { <span class="badge off">Inactivo</span> }<small>{{ r.permissions.length }} permisos</small></span></label>
              }
            </div>
            <fieldset class="group"><legend>Asignaciones con alcance acotado</legend>
              @for (a of scoped(m); track a.id) {
                <div class="row">{{ a.roleName }} <span class="muted">{{ scopeLabels[a.scopeType] }}: {{ a.scopeKey }}</span>
                  <button class="btn danger-outline sm" type="button" (click)="unassign(a)"><i class="fa-solid fa-minus" aria-hidden="true"></i> Quitar</button></div>
              } @empty { <p class="muted">Sin asignaciones acotadas.</p> }
              <form class="row mt" (ngSubmit)="assignScoped(m)">
                <select name="srole" aria-label="Rol" [(ngModel)]="scopedForm.roleId">@for (r of activeRoles(); track r.id) { <option [value]="r.id">{{ r.name }}</option> }</select>
                <select name="stype" aria-label="Alcance" [(ngModel)]="scopedForm.scopeType">
                  <option value="Environment">Ambiente</option><option value="Application">Aplicación</option><option value="Project">Proyecto</option><option value="Resource">Recurso</option>
                </select>
                <input name="skey" class="grow" placeholder="Clave (p. ej. prod, vacaciones, studio-bi:ventas)" aria-label="Clave del alcance" [(ngModel)]="scopedForm.scopeKey" />
                <button class="btn secondary" type="submit"><i class="fa-solid fa-plus" aria-hidden="true"></i> Agregar</button>
              </form>
            </fieldset>
            @if (inherited(m).length) {
              <fieldset class="group"><legend>Heredados de grupos</legend>
                @for (a of inherited(m); track a.id) { <div>{{ a.roleName }} <span class="muted">grupo {{ a.groupName }} · {{ scopeLabels[a.scopeType] }}{{ a.scopeKey !== '*' ? ': ' + a.scopeKey : '' }}</span></div> }
                <p class="muted">Se administran en Roles y permisos › Grupos.</p>
              </fieldset>
            }
          </div>
          <footer><button class="btn secondary" type="button" (click)="close()"><i class="fa-solid fa-xmark" aria-hidden="true"></i> Cancelar</button><button class="btn" type="button" (click)="saveRoles(m)" [disabled]="busy()"><i class="fa-solid fa-floppy-disk" aria-hidden="true"></i> Guardar roles</button></footer>
        </div>
      </div>
    }

    @if (dialog() === 'access' && selected(); as m) {
      <div class="modal-backdrop" (click)="close()">
        <div class="modal wide" role="dialog" aria-modal="true" aria-labelledby="access-title" (click)="$event.stopPropagation()">
          <header><h2 id="access-title">Acceso efectivo de {{ m.displayName }}</h2><p>Permisos que el servidor concede hoy, con el rol y el alcance que los otorga.</p></header>
          <div class="body">
            @if (dialogError()) { <div class="alert error" role="alert">{{ dialogError() }}</div> }
            @if (access(); as a) {
              <div class="table-wrap">
                <table>
                  <thead><tr><th>Permiso</th><th>Rol</th><th>Origen</th><th>Alcance</th></tr></thead>
                  <tbody>
                    @for (g of a.grants; track $index) {
                      <tr><td>{{ permissionName(g.permission) }}<small class="muted"> {{ g.permission }}</small></td><td>{{ g.roleName }}</td><td>{{ g.via }}</td>
                        <td>{{ scopeLabels[g.scopeType] ?? g.scopeType }}{{ g.scopeKey !== '*' ? ': ' + g.scopeKey : '' }}</td></tr>
                    } @empty { <tr><td colspan="4" class="empty">Sin permisos efectivos (membresía inactiva o sin roles).</td></tr> }
                  </tbody>
                </table>
              </div>
              <form class="row" (ngSubmit)="check(m)">
                <select name="cperm" aria-label="Permiso a comprobar" [(ngModel)]="checkForm.permission">
                  @for (p of catalog(); track p.code) { <option [value]="p.code">{{ p.name }}</option> }
                </select>
                <input name="capp" placeholder="Aplicación (opcional)" aria-label="Aplicación" [(ngModel)]="checkForm.application" />
                <input name="cenv" placeholder="Ambiente (opcional)" aria-label="Ambiente" [(ngModel)]="checkForm.environment" />
                <button class="btn secondary" type="submit"><i class="fa-solid fa-magnifying-glass" aria-hidden="true"></i> Comprobar</button>
              </form>
              @if (a.check; as c) {
                <div class="alert" [class.ok]="c.allowed" [class.error]="!c.allowed" role="status"><strong>{{ c.allowed ? 'Permitido' : 'Denegado' }}.</strong> {{ c.reason }}
                  @for (s of c.sources; track s) { <div>{{ s }}</div> }</div>
              }
            } @else { <p class="muted">Cargando…</p> }
          </div>
          <footer><button class="btn secondary" type="button" (click)="close()"><i class="fa-solid fa-xmark" aria-hidden="true"></i> Cerrar</button></footer>
        </div>
      </div>
    }
  `,
})
export class MembersPage {
  private readonly api = inject(Api);
  private readonly reauth = inject(Reauth);
  readonly store = inject(SessionStore);
  readonly scopeLabels = scopeLabels;
  readonly initials = initials;
  readonly members = signal<Member[]>([]);
  readonly roles = signal<Role[]>([]);
  readonly catalog = signal<Permission[]>([]);
  readonly message = signal('');
  readonly error = signal('');
  readonly search = signal('');
  readonly status = signal('');
  readonly roleFilter = signal('');
  readonly page = signal(1);
  readonly size = signal(10);
  readonly dialog = signal<Dialog>(null);
  readonly dialogError = signal('');
  readonly busy = signal(false);
  readonly selected = signal<Member | null>(null);
  readonly selectedRoles = signal<string[]>([]);
  readonly access = signal<Access | null>(null);
  readonly canRoles = computed(() => this.store.has('portal.roles.manage'));
  readonly activeRoles = computed(() => this.roles().filter((r) => r.isActive));
  readonly filtered = computed(() => {
    const q = this.search().toLowerCase().trim();
    const role = this.roleFilter();
    return this.members().filter((m) => (!q || `${m.displayName} ${m.email}`.toLowerCase().includes(q))
      && (!this.status() || m.status === this.status())
      && (!role || (role === 'none' ? m.assignments.length === 0 : m.assignments.some((a) => a.roleId === role))));
  });
  readonly paged = computed(() => pageOf(this.filtered(), this.page(), this.size()));
  form = { email: '', displayName: '', roleKeys: [] as string[] };
  scopedForm = { roleId: '', scopeType: 'Application', scopeKey: '' };
  checkForm = { permission: '', application: '', environment: '' };

  constructor() { void this.load(); }

  statusLabel(s: string): string { return ({ Active: 'Activo', Invited: 'Invitado', Suspended: 'Suspendido' } as Record<string, string>)[s] ?? s; }
  describe(a: Assignment): string {
    return `${a.roleName} · ${scopeLabels[a.scopeType] ?? a.scopeType}${a.scopeKey !== '*' ? ': ' + a.scopeKey : ''}${a.groupName ? ' · grupo ' + a.groupName : ' · asignación directa'}`;
  }
  scoped(m: Member): Assignment[] { return m.assignments.filter((a) => !a.groupName && a.scopeType !== 'Tenant'); }
  inherited(m: Member): Assignment[] { return m.assignments.filter((a) => !!a.groupName); }
  isSelf(m: Member): boolean { return m.userId === this.store.me()?.user?.id; }
  permissionName(code: string): string { return this.catalog().find((p) => p.code === code)?.name ?? code; }

  async load(): Promise<void> {
    this.error.set('');
    try {
      const [members, roles, catalog] = await Promise.all([
        this.api.get<Member[]>('/api/v1/admin/members'), this.api.get<Role[]>('/api/v1/admin/roles'), this.api.get<Permission[]>('/api/v1/admin/permissions'),
      ]);
      this.members.set(members);
      this.roles.set(roles);
      this.catalog.set(catalog);
    } catch (e) { this.error.set(problemMessage(e)); }
  }

  close(): void { if (!this.busy()) { this.dialog.set(null); this.selected.set(null); this.access.set(null); } }

  private open(kind: Dialog, m: Member | null): void { this.dialogError.set(''); this.message.set(''); this.selected.set(m); this.dialog.set(kind); }

  openCreate(): void {
    const fallback = this.activeRoles().find((r) => r.key === 'business-user')?.key;
    this.form = { email: '', displayName: '', roleKeys: fallback ? [fallback] : [] };
    this.open('create', null);
  }
  openEdit(m: Member): void { this.form = { email: m.email, displayName: m.displayName, roleKeys: [] }; this.open('edit', m); }
  openRoles(m: Member): void {
    this.selectedRoles.set(m.assignments.filter((a) => !a.groupName && a.scopeType === 'Tenant').map((a) => a.roleId));
    this.scopedForm = { roleId: this.activeRoles()[0]?.id ?? '', scopeType: 'Application', scopeKey: '' };
    this.open('roles', m);
  }
  async openAccess(m: Member): Promise<void> {
    this.access.set(null);
    this.checkForm = { permission: this.catalog()[0]?.code ?? '', application: '', environment: '' };
    this.open('access', m);
    try { this.access.set(await this.api.get<Access>(`/api/v1/admin/access/${m.userId}`)); } catch (e) { this.dialogError.set(problemMessage(e)); }
  }

  toggleKey(key: string): void { this.form.roleKeys = this.form.roleKeys.includes(key) ? this.form.roleKeys.filter((x) => x !== key) : [...this.form.roleKeys, key]; }
  toggleRole(id: string): void { this.selectedRoles.update((ids) => ids.includes(id) ? ids.filter((x) => x !== id) : [...ids, id]); }

  /** Ejecuta una acción de un diálogo: si falla, el error queda dentro del diálogo; si funciona, se cierra y se recarga. */
  private async run(action: () => Promise<unknown>, ok: string, keepOpen = false): Promise<void> {
    this.busy.set(true); this.dialogError.set('');
    try {
      await this.reauth.run(action);
      this.busy.set(false);
      this.message.set(ok);
      if (!keepOpen) this.close();
      await this.load();
      if (keepOpen) { const m = this.members().find((x) => x.membershipId === this.selected()?.membershipId); if (m) this.selected.set(m); }
    } catch (e) { this.busy.set(false); this.dialogError.set(problemMessage(e)); }
  }

  /** Acción directa sobre una fila (sin diálogo). */
  private async act(action: () => Promise<unknown>, ok: string): Promise<void> {
    this.message.set(''); this.error.set('');
    try { await this.reauth.run(action); this.message.set(ok); await this.load(); } catch (e) { this.error.set(problemMessage(e)); }
  }

  create(): Promise<void> {
    return this.run(() => this.api.post('/api/v1/admin/members/invitations', { email: this.form.email, displayName: this.form.displayName || null, roleKeys: this.form.roleKeys }),
      `Usuario creado. Se envió la invitación a ${this.form.email}.`);
  }
  saveEdit(): Promise<void> {
    const m = this.selected()!;
    return this.run(() => this.api.put(`/api/v1/admin/members/${m.membershipId}`, { displayName: this.form.displayName }), 'Usuario actualizado.');
  }
  saveRoles(m: Member): Promise<void> {
    return this.run(() => this.api.put(`/api/v1/admin/members/${m.membershipId}/roles`, { roleIds: this.selectedRoles() }), `Roles de ${m.displayName} actualizados.`);
  }
  assignScoped(m: Member): Promise<void> {
    return this.run(() => this.api.post('/api/v1/admin/assignments', {
      membershipId: m.membershipId, roleId: this.scopedForm.roleId, scopeType: this.scopedForm.scopeType, scopeKey: this.scopedForm.scopeKey,
    }), 'Asignación agregada.', true);
  }
  unassign(a: Assignment): Promise<void> { return this.run(() => this.api.delete(`/api/v1/admin/assignments/${a.id}`), 'Asignación retirada.', true); }
  async check(m: Member): Promise<void> {
    this.dialogError.set('');
    try {
      this.access.set(await this.api.get<Access>(`/api/v1/admin/access/${m.userId}`, {
        permission: this.checkForm.permission, application: this.checkForm.application || undefined, environment: this.checkForm.environment || undefined,
      }));
    } catch (e) { this.dialogError.set(problemMessage(e)); }
  }

  setStatus(m: Member, status: string): Promise<void> {
    return this.act(() => this.api.put(`/api/v1/admin/members/${m.membershipId}/status`, { status }), status === 'Suspended' ? `${m.displayName} quedó suspendido.` : `${m.displayName} quedó activo.`);
  }
  resend(m: Member): Promise<void> { return this.act(() => this.api.post(`/api/v1/admin/members/${m.membershipId}/invitation`), `Se reenvió la invitación a ${m.email}.`); }
  unlock(m: Member): Promise<void> { return this.act(() => this.api.post(`/api/v1/admin/users/${m.userId}/unlock`), 'Cuenta desbloqueada.'); }
  remove(m: Member): Promise<void> {
    if (!confirm(`¿Retirar a ${m.displayName} de la organización? Pierde sus roles y sus sesiones en las aplicaciones. La cuenta no se borra.`)) return Promise.resolve();
    return this.act(() => this.api.delete(`/api/v1/admin/members/${m.membershipId}`), `${m.displayName} fue retirado de la organización.`);
  }
}
