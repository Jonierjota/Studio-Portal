import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Api, problemMessage } from '../core/api';
import { Reauth } from '../core/reauth';
import { SessionStore } from '../core/session';
import { Pager, pageOf, scopeLabels } from './paging';
import { AdminNavigation } from './admin-navigation';

interface Role { id: string; key: string; name: string; description?: string | null; isActive: boolean; createdFromTemplate: boolean; permissions: string[]; assignments: number; }
interface Permission { code: string; name: string; productKey?: string | null; isAdministrative: boolean; productEnabled: boolean; }
interface Assignment { id: string; roleId: string; roleKey: string; roleName: string; scopeType: string; scopeKey: string; groupName?: string | null; }
interface Group { id: string; key: string; name: string; externalGroupId?: string | null; membershipIds: string[]; assignments: Assignment[]; }
interface Member { membershipId: string; displayName: string; email: string; status: string; }

type Tab = 'roles' | 'permissions' | 'groups';
type Dialog = 'role' | 'permissions' | 'group' | null;

const productNames: Record<string, string> = {
  'studio-forms': 'Studio Forms', 'studio-bi': 'Studio BI', 'studio-brm': 'Studio BRM', 'studio-workflow': 'Studio Workflow', 'studio-ia': 'Studio IA',
};

/** Roles, catálogo de permisos y grupos (equivalente a la pestaña Roles y permisos de SAC, más grupos con roles heredados). */
@Component({
  host: { class: 'admin-page' },
  imports: [FormsModule, Pager, AdminNavigation],
  template: `
    <div class="page-head">
      <div><h1>Roles y permisos</h1><p>Los roles agrupan permisos del catálogo. Se asignan a personas o a grupos, en toda la organización o con alcance acotado.</p></div>
      <div class="row">
        <button class="btn secondary" type="button" (click)="load()"><i class="fa-solid fa-arrows-rotate" aria-hidden="true"></i> Actualizar</button>
        @if (tab() === 'roles') { <button class="btn" type="button" (click)="openRole(null)"><i class="fa-solid fa-key" aria-hidden="true"></i> Crear rol</button> }
        @if (tab() === 'groups') { <button class="btn" type="button" (click)="openGroup(null)"><i class="fa-solid fa-user-group" aria-hidden="true"></i> Crear grupo</button> }
      </div>
    </div>
    <app-admin-navigation />
    @if (message()) { <div class="alert ok" role="status">{{ message() }}</div> }
    @if (error()) { <div class="alert error" role="alert">{{ error() }}</div> }

    <nav class="tabs" aria-label="Secciones">
      <button type="button" [class.active]="tab() === 'roles'" (click)="setTab('roles')">Roles <b>{{ roles().length }}</b></button>
      <button type="button" [class.active]="tab() === 'permissions'" (click)="setTab('permissions')">Permisos <b>{{ catalog().length }}</b></button>
      <button type="button" [class.active]="tab() === 'groups'" (click)="setTab('groups')">Grupos <b>{{ groups().length }}</b></button>
    </nav>

    @if (tab() === 'roles') {
      <article class="panel">
        <div class="panel-title"><div><h2>Roles</h2><span>{{ filteredRoles().length }} de {{ roles().length }} roles · {{ catalog().length }} permisos en el catálogo</span></div></div>
        <div class="filters">
          <input type="search" placeholder="Buscar rol por nombre, clave o descripción…" aria-label="Buscar rol" [ngModel]="search()" (ngModelChange)="search.set($event); page.set(1)" />
          <select aria-label="Estado" [ngModel]="status()" (ngModelChange)="status.set($event); page.set(1)">
            <option value="">Todos los estados</option><option value="true">Activo</option><option value="false">Inactivo</option>
          </select>
        </div>
        <div class="table-wrap">
          <table>
            <thead><tr><th>Rol</th><th>Descripción</th><th>Permisos</th><th>Asignaciones</th><th>Estado</th><th></th></tr></thead>
            <tbody>
              @for (r of pagedRoles(); track r.id) {
                <tr>
                  <td><strong>{{ r.name }}</strong><small class="muted" style="display:block">{{ r.key }}{{ r.createdFromTemplate ? ' · plantilla' : '' }}</small></td>
                  <td>{{ r.description || '—' }}</td>
                  <td><div class="chips">
                    @for (code of r.permissions.slice(0, 4); track code) { <span [title]="code">{{ permissionName(code) }}</span> }
                    @if (r.permissions.length > 4) { <span class="inherited">+{{ r.permissions.length - 4 }}</span> }
                    @if (!r.permissions.length) { <small class="muted">Sin permisos</small> }
                  </div></td>
                  <td>{{ r.assignments }}</td>
                  <td><span class="badge" [class.off]="!r.isActive">{{ r.isActive ? 'Activo' : 'Inactivo' }}</span></td>
                  <td><div class="actions">
                    <button class="btn secondary sm" type="button" (click)="openRole(r)"><i class="fa-solid fa-pen-to-square" aria-hidden="true"></i> Editar</button>
                    <button class="btn secondary sm" type="button" (click)="openPermissions(r)"><i class="fa-solid fa-key" aria-hidden="true"></i> Permisos</button>
                    @if (r.assignments === 0) { <button class="btn danger-outline sm" type="button" (click)="deleteRole(r)"><i class="fa-solid fa-trash-can" aria-hidden="true"></i> Eliminar</button> }
                  </div></td>
                </tr>
              } @empty { <tr><td colspan="6" class="empty">No se encontraron roles.</td></tr> }
            </tbody>
          </table>
        </div>
        <app-pager [total]="filteredRoles().length" [(page)]="page" [(size)]="size" />
      </article>
    }

    @if (tab() === 'permissions') {
      <article class="panel">
        <div class="panel-title"><div><h2>Catálogo de permisos</h2><span>Los códigos son estables: los productos los reciben en sus tokens. Marca de verificación = el rol incluye el permiso.</span></div></div>
        <div class="filters">
          <input type="search" placeholder="Buscar permiso por nombre o código…" aria-label="Buscar permiso" [ngModel]="permissionSearch()" (ngModelChange)="permissionSearch.set($event)" />
          <select aria-label="Producto" [ngModel]="productFilter()" (ngModelChange)="productFilter.set($event)">
            <option value="">Todos los productos</option>
            @for (g of permissionGroups(); track g.key) { <option [value]="g.key">{{ g.name }}</option> }
          </select>
        </div>
        <div class="table-wrap">
          <table class="matrix">
            <thead><tr><th>Permiso</th><th>Producto</th>@for (r of activeRoles(); track r.id) { <th class="rot" [title]="r.key">{{ r.name }}</th> }</tr></thead>
            <tbody>
              @for (p of filteredPermissions(); track p.code) {
                <tr>
                  <td>{{ p.name }} @if (p.isAdministrative) { <span class="badge">Administrativo</span> }<small class="muted" style="display:block">{{ p.code }}</small></td>
                  <td>{{ groupName(p) }} @if (!p.productEnabled) { <span class="badge off">No habilitado</span> }</td>
                  @for (r of activeRoles(); track r.id) { <td class="mark">{{ r.permissions.includes(p.code) ? '✓' : '' }}</td> }
                </tr>
              } @empty { <tr><td [attr.colspan]="2 + activeRoles().length" class="empty">No se encontraron permisos.</td></tr> }
            </tbody>
          </table>
        </div>
      </article>
    }

    @if (tab() === 'groups') {
      <article class="panel">
        <div class="panel-title"><div><h2>Grupos</h2><span>Los integrantes heredan los roles asignados al grupo. Un grupo puede corresponder a un grupo del proveedor corporativo.</span></div></div>
        <div class="table-wrap">
          <table>
            <thead><tr><th>Grupo</th><th>Integrantes</th><th>Roles</th><th>Grupo externo</th><th></th></tr></thead>
            <tbody>
              @for (g of groups(); track g.id) {
                <tr>
                  <td><strong>{{ g.name }}</strong><small class="muted" style="display:block">{{ g.key }}</small></td>
                  <td>{{ g.membershipIds.length }}</td>
                  <td><div class="chips">@for (a of g.assignments; track a.id) { <span [class.scoped]="a.scopeType !== 'Tenant'">{{ a.roleName }}{{ a.scopeType !== 'Tenant' ? ' · ' + a.scopeKey : '' }}</span> } @empty { <small class="muted">Sin roles</small> }</div></td>
                  <td>{{ g.externalGroupId || '—' }}</td>
                  <td><div class="actions">
                    <button class="btn secondary sm" type="button" (click)="openGroup(g)"><i class="fa-solid fa-pen-to-square" aria-hidden="true"></i> Editar</button>
                    <button class="btn danger-outline sm" type="button" (click)="deleteGroup(g)"><i class="fa-solid fa-trash-can" aria-hidden="true"></i> Eliminar</button>
                  </div></td>
                </tr>
              } @empty { <tr><td colspan="5" class="empty">Aún no hay grupos.</td></tr> }
            </tbody>
          </table>
        </div>
      </article>
    }

    @if (dialog() === 'role') {
      <div class="modal-backdrop" (click)="close()">
        <form class="modal" role="dialog" aria-modal="true" aria-labelledby="role-title" (click)="$event.stopPropagation()" (ngSubmit)="saveRole()">
          <header><h2 id="role-title">{{ roleForm.id ? 'Editar rol' : 'Crear rol' }}</h2><p>Define los permisos con el botón Permisos de la tabla.</p></header>
          <div class="body">
            @if (dialogError()) { <div class="alert error" role="alert">{{ dialogError() }}</div> }
            <label>Clave <input name="key" required [(ngModel)]="roleForm.key" [disabled]="!!roleForm.id" placeholder="p. ej. analista-ventas" /></label>
            <label>Nombre <input name="name" required [(ngModel)]="roleForm.name" /></label>
            <label>Descripción <textarea name="desc" rows="2" [(ngModel)]="roleForm.description"></textarea></label>
            <label class="check"><input type="checkbox" name="active" [(ngModel)]="roleForm.isActive" /> Activo (un rol inactivo no otorga permisos)</label>
          </div>
          <footer><button class="btn secondary" type="button" (click)="close()"><i class="fa-solid fa-xmark" aria-hidden="true"></i> Cancelar</button><button class="btn" type="submit" [disabled]="busy()"><i class="fa-solid fa-floppy-disk" aria-hidden="true"></i> Guardar</button></footer>
        </form>
      </div>
    }

    @if (dialog() === 'permissions' && selectedRole(); as r) {
      <div class="modal-backdrop" (click)="close()">
        <div class="modal wide" role="dialog" aria-modal="true" aria-labelledby="perm-title" (click)="$event.stopPropagation()">
          <header><h2 id="perm-title">Permisos de {{ r.name }}</h2><p>{{ selectedPermissions().length }} seleccionados. Solo puedes otorgar permisos administrativos que tú tienes; no puedes editar un rol que tienes asignado.</p></header>
          <div class="body">
            @if (dialogError()) { <div class="alert error" role="alert">{{ dialogError() }}</div> }
            @for (g of permissionGroups(); track g.key) {
              <fieldset class="group"><legend>{{ g.name }}</legend>
                <div class="check-list">
                  @for (p of g.items; track p.code) {
                    <label><input type="checkbox" [checked]="selectedPermissions().includes(p.code)" [disabled]="!p.productEnabled && !selectedPermissions().includes(p.code)" (change)="togglePermission(p.code)" />
                      <span>{{ p.name }} @if (p.isAdministrative) { <span class="badge">Administrativo</span> }<small>{{ p.code }}{{ p.productEnabled ? '' : ' · producto no habilitado' }}</small></span></label>
                  }
                </div>
              </fieldset>
            }
          </div>
          <footer><button class="btn secondary" type="button" (click)="close()"><i class="fa-solid fa-xmark" aria-hidden="true"></i> Cancelar</button><button class="btn" type="button" (click)="savePermissions(r)" [disabled]="busy()"><i class="fa-solid fa-floppy-disk" aria-hidden="true"></i> Guardar permisos</button></footer>
        </div>
      </div>
    }

    @if (dialog() === 'group') {
      <div class="modal-backdrop" (click)="close()">
        <div class="modal wide" role="dialog" aria-modal="true" aria-labelledby="group-title" (click)="$event.stopPropagation()">
          <header><h2 id="group-title">{{ groupForm.id ? 'Editar grupo' : 'Crear grupo' }}</h2><p>Los roles del grupo se aplican a todos sus integrantes.</p></header>
          <div class="body">
            @if (dialogError()) { <div class="alert error" role="alert">{{ dialogError() }}</div> }
            <div class="row">
              <label class="grow">Clave <input name="gkey" [(ngModel)]="groupForm.key" [disabled]="!!groupForm.id" placeholder="p. ej. ventas" /></label>
              <label class="grow">Nombre <input name="gname" [(ngModel)]="groupForm.name" /></label>
            </div>
            <label>Identificador en el proveedor corporativo (opcional) <input name="gext" [(ngModel)]="groupForm.externalGroupId" placeholder="ID estable del grupo, no su nombre visible" /></label>
            <fieldset class="group"><legend>Integrantes ({{ groupMembers().length }})</legend>
              @if (members().length) {
                <input type="search" placeholder="Filtrar personas…" aria-label="Filtrar personas" [ngModel]="memberSearch()" (ngModelChange)="memberSearch.set($event)" />
                <div class="check-list mt">
                  @for (m of filteredMembers(); track m.membershipId) {
                    <label><input type="checkbox" [checked]="groupMembers().includes(m.membershipId)" (change)="toggleMember(m.membershipId)" /><span>{{ m.displayName }}<small>{{ m.email }}</small></span></label>
                  }
                </div>
              } @else { <p class="muted">Necesitas el permiso de administrar usuarios para ver y elegir integrantes.</p> }
            </fieldset>
            @if (groupForm.id) {
              <fieldset class="group"><legend>Roles del grupo</legend>
                @for (a of currentGroup()?.assignments ?? []; track a.id) {
                  <div class="row">{{ a.roleName }} <span class="muted">{{ scopeLabels[a.scopeType] }}{{ a.scopeKey !== '*' ? ': ' + a.scopeKey : '' }}</span>
                    <button class="btn danger-outline sm" type="button" (click)="unassign(a)"><i class="fa-solid fa-minus" aria-hidden="true"></i> Quitar</button></div>
                } @empty { <p class="muted">Sin roles.</p> }
                <form class="row mt" (ngSubmit)="assignGroup()">
                  <select name="grole" aria-label="Rol" [(ngModel)]="groupAssign.roleId">@for (r of activeRoles(); track r.id) { <option [value]="r.id">{{ r.name }}</option> }</select>
                  <select name="gscope" aria-label="Alcance" [(ngModel)]="groupAssign.scopeType">
                    <option value="Tenant">Toda la organización</option><option value="Environment">Ambiente</option><option value="Application">Aplicación</option>
                    <option value="Project">Proyecto</option><option value="Resource">Recurso</option>
                  </select>
                  @if (groupAssign.scopeType !== 'Tenant') { <input name="gskey" placeholder="Clave del alcance" aria-label="Clave del alcance" [(ngModel)]="groupAssign.scopeKey" /> }
                  <button class="btn secondary" type="submit"><i class="fa-solid fa-key" aria-hidden="true"></i> Asignar rol</button>
                </form>
              </fieldset>
            } @else { <p class="muted">Guarda el grupo para asignarle roles.</p> }
          </div>
          <footer><button class="btn secondary" type="button" (click)="close()"><i class="fa-solid fa-xmark" aria-hidden="true"></i> Cerrar</button><button class="btn" type="button" (click)="saveGroup()" [disabled]="busy()"><i class="fa-solid fa-floppy-disk" aria-hidden="true"></i> Guardar grupo</button></footer>
        </div>
      </div>
    }
  `,
})
export class RolesPage {
  private readonly api = inject(Api);
  private readonly reauth = inject(Reauth);
  private readonly store = inject(SessionStore);
  readonly scopeLabels = scopeLabels;
  readonly roles = signal<Role[]>([]);
  readonly catalog = signal<Permission[]>([]);
  readonly groups = signal<Group[]>([]);
  readonly members = signal<Member[]>([]);
  readonly tab = signal<Tab>('roles');
  readonly message = signal('');
  readonly error = signal('');
  readonly search = signal('');
  readonly status = signal('');
  readonly permissionSearch = signal('');
  readonly productFilter = signal('');
  readonly memberSearch = signal('');
  readonly page = signal(1);
  readonly size = signal(10);
  readonly dialog = signal<Dialog>(null);
  readonly dialogError = signal('');
  readonly busy = signal(false);
  readonly selectedRole = signal<Role | null>(null);
  readonly selectedPermissions = signal<string[]>([]);
  readonly groupMembers = signal<string[]>([]);
  readonly activeRoles = computed(() => this.roles().filter((r) => r.isActive));
  readonly filteredRoles = computed(() => {
    const q = this.search().toLowerCase().trim();
    return this.roles().filter((r) => (!q || `${r.name} ${r.key} ${r.description ?? ''}`.toLowerCase().includes(q)) && (!this.status() || String(r.isActive) === this.status()));
  });
  readonly pagedRoles = computed(() => pageOf(this.filteredRoles(), this.page(), this.size()));
  readonly permissionGroups = computed(() => {
    const map = new Map<string, Permission[]>();
    for (const p of this.catalog()) map.set(this.groupKey(p), [...(map.get(this.groupKey(p)) ?? []), p]);
    return [...map.entries()].map(([key, items]) => ({ key, name: this.groupName(items[0]), items }));
  });
  readonly filteredPermissions = computed(() => {
    const q = this.permissionSearch().toLowerCase().trim();
    return this.catalog().filter((p) => (!q || `${p.name} ${p.code}`.toLowerCase().includes(q)) && (!this.productFilter() || this.groupKey(p) === this.productFilter()));
  });
  readonly filteredMembers = computed(() => {
    const q = this.memberSearch().toLowerCase().trim();
    return this.members().filter((m) => !q || `${m.displayName} ${m.email}`.toLowerCase().includes(q));
  });
  readonly currentGroup = computed(() => this.groups().find((g) => g.id === this.groupId()));
  private readonly groupId = signal<string | null>(null);
  roleForm = { id: '', key: '', name: '', description: '', isActive: true };
  groupForm = { id: '', key: '', name: '', externalGroupId: '' };
  groupAssign = { roleId: '', scopeType: 'Tenant', scopeKey: '' };

  constructor() { void this.load(); }

  groupKey(p: Permission): string { return p.isAdministrative ? 'portal' : p.productKey ?? 'portal'; }
  groupName(p: Permission): string { return p.isAdministrative || !p.productKey ? 'Administración del portal' : productNames[p.productKey] ?? p.productKey; }
  permissionName(code: string): string { return this.catalog().find((p) => p.code === code)?.name ?? code; }
  setTab(t: Tab): void { this.tab.set(t); this.page.set(1); }

  async load(): Promise<void> {
    this.error.set('');
    try {
      const [roles, catalog, groups] = await Promise.all([
        this.api.get<Role[]>('/api/v1/admin/roles'), this.api.get<Permission[]>('/api/v1/admin/permissions'), this.api.get<Group[]>('/api/v1/admin/groups'),
      ]);
      this.roles.set(roles);
      this.catalog.set(catalog);
      this.groups.set(groups);
      if (this.store.has('portal.users.manage')) this.members.set(await this.api.get<Member[]>('/api/v1/admin/members'));
    } catch (e) { this.error.set(problemMessage(e)); }
  }

  close(): void { if (!this.busy()) { this.dialog.set(null); this.selectedRole.set(null); this.groupId.set(null); } }
  private open(kind: Dialog): void { this.dialogError.set(''); this.message.set(''); this.dialog.set(kind); }

  private async run(action: () => Promise<unknown>, ok: string, keepOpen = false): Promise<void> {
    this.busy.set(true); this.dialogError.set('');
    try {
      await this.reauth.run(action);
      this.busy.set(false);
      this.message.set(ok);
      if (!keepOpen) this.close();
      await this.load();
    } catch (e) { this.busy.set(false); this.dialogError.set(problemMessage(e)); }
  }

  private async act(action: () => Promise<unknown>, ok: string): Promise<void> {
    this.message.set(''); this.error.set('');
    try { await this.reauth.run(action); this.message.set(ok); await this.load(); } catch (e) { this.error.set(problemMessage(e)); }
  }

  // ----- Roles -----
  openRole(r: Role | null): void {
    this.roleForm = { id: r?.id ?? '', key: r?.key ?? '', name: r?.name ?? '', description: r?.description ?? '', isActive: r?.isActive ?? true };
    this.selectedRole.set(r);
    this.open('role');
  }
  saveRole(): Promise<void> {
    const f = this.roleForm;
    const permissions = this.selectedRole()?.permissions ?? [];
    const body = { key: f.key, name: f.name, description: f.description || null, isActive: f.isActive, permissions };
    return this.run(() => f.id ? this.api.put(`/api/v1/admin/roles/${f.id}`, body) : this.api.post('/api/v1/admin/roles', body), f.id ? 'Rol actualizado.' : 'Rol creado. Ahora define sus permisos.');
  }
  openPermissions(r: Role): void { this.selectedRole.set(r); this.selectedPermissions.set([...r.permissions]); this.open('permissions'); }
  togglePermission(code: string): void { this.selectedPermissions.update((x) => x.includes(code) ? x.filter((c) => c !== code) : [...x, code]); }
  savePermissions(r: Role): Promise<void> {
    const body = { key: r.key, name: r.name, description: r.description ?? null, isActive: r.isActive, permissions: this.selectedPermissions() };
    return this.run(() => this.api.put(`/api/v1/admin/roles/${r.id}`, body), `Permisos de ${r.name} actualizados.`);
  }
  deleteRole(r: Role): Promise<void> {
    if (!confirm(`¿Eliminar el rol ${r.name}? Esta acción no se puede deshacer.`)) return Promise.resolve();
    return this.act(() => this.api.delete(`/api/v1/admin/roles/${r.id}`), `Rol ${r.name} eliminado.`);
  }

  // ----- Grupos -----
  openGroup(g: Group | null): void {
    this.groupForm = { id: g?.id ?? '', key: g?.key ?? '', name: g?.name ?? '', externalGroupId: g?.externalGroupId ?? '' };
    this.groupMembers.set([...(g?.membershipIds ?? [])]);
    this.groupAssign = { roleId: this.activeRoles()[0]?.id ?? '', scopeType: 'Tenant', scopeKey: '' };
    this.memberSearch.set('');
    this.groupId.set(g?.id ?? null);
    this.open('group');
  }
  toggleMember(id: string): void { this.groupMembers.update((x) => x.includes(id) ? x.filter((m) => m !== id) : [...x, id]); }
  async saveGroup(): Promise<void> {
    const f = this.groupForm;
    const body = { key: f.key, name: f.name, externalGroupId: f.externalGroupId || null, membershipIds: this.groupMembers() };
    this.busy.set(true); this.dialogError.set('');
    try {
      const result = await this.reauth.run(() => f.id ? this.api.put<{ id: string }>(`/api/v1/admin/groups/${f.id}`, body) : this.api.post<{ id: string }>('/api/v1/admin/groups', body));
      this.busy.set(false);
      this.message.set(f.id ? 'Grupo actualizado.' : 'Grupo creado. Ya puedes asignarle roles.');
      await this.load();
      if (!f.id) { this.groupForm.id = result.id; this.groupId.set(result.id); } else this.close();
    } catch (e) { this.busy.set(false); this.dialogError.set(problemMessage(e)); }
  }
  assignGroup(): Promise<void> {
    const a = this.groupAssign;
    return this.run(() => this.api.post('/api/v1/admin/assignments', {
      groupId: this.groupForm.id, roleId: a.roleId, scopeType: a.scopeType, scopeKey: a.scopeType === 'Tenant' ? null : a.scopeKey,
    }), 'Rol asignado al grupo.', true);
  }
  unassign(a: Assignment): Promise<void> { return this.run(() => this.api.delete(`/api/v1/admin/assignments/${a.id}`), 'Rol retirado del grupo.', true); }
  deleteGroup(g: Group): Promise<void> {
    if (!confirm(`¿Eliminar el grupo ${g.name}? Sus integrantes pierden los roles heredados del grupo.`)) return Promise.resolve();
    return this.act(() => this.api.delete(`/api/v1/admin/groups/${g.id}`), `Grupo ${g.name} eliminado.`);
  }
}
