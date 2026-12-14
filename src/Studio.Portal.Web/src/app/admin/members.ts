import { Component, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Api, problemMessage } from '../core/api';
import { Reauth } from '../core/reauth';

interface Assignment { id: string; roleId: string; roleKey: string; roleName: string; scopeType: string; scopeKey: string; groupName?: string; }
interface Member { membershipId: string; userId: string; email: string; displayName: string; status: string; userStatus: string; mfaEnabled: boolean; locked: boolean; assignments: Assignment[]; groups: string[]; }
interface Role { id: string; key: string; name: string; isActive: boolean; }

@Component({
  imports: [FormsModule],
  template: `
    <h1>Miembros</h1>
    <p class="lead">Invita personas y asigna roles con su alcance. Nadie puede cambiar sus propios privilegios.</p>
    @if (message()) { <div class="alert ok" role="status">{{ message() }}</div> }
    @if (error()) { <div class="alert error" role="alert">{{ error() }}</div> }

    <form class="card row" (ngSubmit)="invite()">
      <label class="grow">Correo <input name="email" type="email" required [(ngModel)]="email" /></label>
      <label class="grow">Nombre <input name="name" [(ngModel)]="name" /></label>
      <label>Rol
        <select name="role" [(ngModel)]="inviteRole">@for (r of roles(); track r.id) { <option [value]="r.key">{{ r.name }}</option> }</select>
      </label>
      <button class="btn" type="submit">Invitar</button>
    </form>

    <div class="table-wrap mt">
      <table>
        <thead><tr><th>Persona</th><th>Estado</th><th>Roles y alcance</th><th>Acciones</th></tr></thead>
        <tbody>
          @for (m of members(); track m.membershipId) {
            <tr>
              <td><strong>{{ m.displayName }}</strong><div class="muted">{{ m.email }}</div>
                @if (m.mfaEnabled) { <span class="badge">MFA</span> } @if (m.locked) { <span class="badge off">Bloqueado</span> }</td>
              <td><span class="badge" [class.off]="m.status !== 'Active'">{{ statusLabel(m.status) }}</span></td>
              <td>
                @for (a of m.assignments; track a.id) {
                  <div class="row">{{ a.roleName }} <span class="muted">{{ scopeLabel(a.scopeType) }}{{ a.scopeKey && a.scopeKey !== '*' ? ': ' + a.scopeKey : '' }}{{ a.groupName ? ' (grupo ' + a.groupName + ')' : '' }}</span>
                    @if (!a.groupName) { <button class="btn link" type="button" (click)="unassign(a.id)" [attr.aria-label]="'Quitar ' + a.roleName">Quitar</button> }
                  </div>
                }
                <form class="row mt" (ngSubmit)="assign(m)">
                  <select [name]="'r' + m.membershipId" [(ngModel)]="assignRole[m.membershipId]" aria-label="Rol">
                    @for (r of roles(); track r.id) { <option [value]="r.id">{{ r.name }}</option> }
                  </select>
                  <select [name]="'s' + m.membershipId" [(ngModel)]="assignScope[m.membershipId]" aria-label="Alcance">
                    <option value="Tenant">Toda la organización</option><option value="Environment">Ambiente</option>
                    <option value="Application">Aplicación</option><option value="Project">Proyecto</option><option value="Resource">Recurso</option>
                  </select>
                  @if ((assignScope[m.membershipId] ?? 'Tenant') !== 'Tenant') {
                    <input [name]="'k' + m.membershipId" placeholder="Clave del alcance" [(ngModel)]="assignKey[m.membershipId]" aria-label="Clave del alcance" />
                  }
                  <button class="btn secondary" type="submit">Asignar</button>
                </form>
              </td>
              <td class="stack">
                @if (m.status === 'Active') { <button class="btn link" type="button" (click)="setStatus(m, 'Suspended')">Suspender</button> }
                @else if (m.status === 'Suspended') { <button class="btn link" type="button" (click)="setStatus(m, 'Active')">Activar</button> }
                @else { <span class="muted">Invitación pendiente</span> }
                @if (m.locked) { <button class="btn link" type="button" (click)="unlock(m)">Desbloquear</button> }
              </td>
            </tr>
          }
        </tbody>
      </table>
    </div>
  `,
})
export class MembersPage {
  private readonly api = inject(Api);
  private readonly reauth = inject(Reauth);
  readonly members = signal<Member[]>([]);
  readonly roles = signal<Role[]>([]);
  readonly message = signal('');
  readonly error = signal('');
  email = '';
  name = '';
  inviteRole = 'business-user';
  assignRole: Record<string, string> = {};
  assignScope: Record<string, string> = {};
  assignKey: Record<string, string> = {};

  constructor() { void this.load(); }

  scopeLabel(s: string): string {
    return ({ Tenant: 'Toda la organización', Environment: 'Ambiente', Application: 'Aplicación', Project: 'Proyecto', Resource: 'Recurso' } as Record<string, string>)[s] ?? s;
  }

  statusLabel(s: string): string { return ({ Active: 'Activo', Invited: 'Invitado', Suspended: 'Suspendido' } as Record<string, string>)[s] ?? s; }

  async load(): Promise<void> {
    try {
      const [members, roles] = await Promise.all([this.api.get<Member[]>('/api/v1/admin/members'), this.api.get<Role[]>('/api/v1/admin/roles')]);
      this.members.set(members);
      this.roles.set(roles.filter((r) => r.isActive));
      for (const m of members) {
        this.assignRole[m.membershipId] ??= this.roles()[0]?.id ?? '';
        this.assignScope[m.membershipId] ??= 'Tenant';
      }
    } catch (e) { this.error.set(problemMessage(e)); }
  }

  private async act(action: () => Promise<unknown>, ok: string): Promise<void> {
    this.message.set(''); this.error.set('');
    try { await this.reauth.run(action); this.message.set(ok); await this.load(); } catch (e) { this.error.set(problemMessage(e)); }
  }

  invite(): Promise<void> {
    return this.act(() => this.api.post('/api/v1/admin/members/invitations', { email: this.email, displayName: this.name || null, roleKeys: [this.inviteRole] })
      .then(() => { this.email = ''; this.name = ''; }), 'Invitación enviada.');
  }
  setStatus(m: Member, status: string): Promise<void> { return this.act(() => this.api.put(`/api/v1/admin/members/${m.membershipId}/status`, { status }), 'Estado actualizado.'); }
  unlock(m: Member): Promise<void> { return this.act(() => this.api.post(`/api/v1/admin/users/${m.userId}/unlock`), 'Cuenta desbloqueada.'); }
  unassign(id: string): Promise<void> { return this.act(() => this.api.delete(`/api/v1/admin/assignments/${id}`), 'Asignación retirada.'); }
  assign(m: Member): Promise<void> {
    const scopeType = this.assignScope[m.membershipId] ?? 'Tenant';
    return this.act(() => this.api.post('/api/v1/admin/assignments', {
      membershipId: m.membershipId, roleId: this.assignRole[m.membershipId] ?? this.roles()[0]?.id, scopeType,
      scopeKey: scopeType === 'Tenant' ? null : this.assignKey[m.membershipId] ?? '',
    }), 'Rol asignado.');
  }
}
