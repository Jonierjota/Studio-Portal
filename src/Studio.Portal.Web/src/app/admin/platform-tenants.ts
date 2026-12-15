import { Component, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Api, problemMessage } from '../core/api';
import { Reauth } from '../core/reauth';

interface Tenant { id: string; key: string; name: string; status: string; products: string[]; domains: { domain: string; verified: boolean }[]; members: number; suspendedReason?: string; }
interface Product { key: string; name: string; securityStatus: string; }

/** Consola de plataforma: organizaciones, productos habilitados y estado de seguridad del catálogo. */
@Component({
  imports: [FormsModule],
  template: `
    <h1>Organizaciones</h1>
    <p class="lead">Administración de plataforma. Ninguna organización ve datos de otra.</p>
    @if (message()) { <div class="alert ok" role="status">{{ message() }}</div> }
    @if (error()) { <div class="alert error" role="alert">{{ error() }}</div> }
    <form class="card stack" (ngSubmit)="create()">
      <h2>Nueva organización</h2>
      <div class="row">
        <label class="grow">Clave <input name="key" required pattern="[a-z0-9-]{3,40}" [(ngModel)]="key" /></label>
        <label class="grow">Nombre <input name="name" required [(ngModel)]="name" /></label>
      </div>
      <div class="row">@for (p of products(); track p.key) {
        <label class="check"><input type="checkbox" [name]="p.key" [checked]="selected.has(p.key)" (change)="toggle(p.key)" /> {{ p.name }}</label>
      }</div>
      <div><button class="btn" type="submit">Crear</button></div>
    </form>
    <div class="table-wrap mt"><table>
      <thead><tr><th>Organización</th><th>Productos</th><th>Miembros</th><th>Estado</th><th>Acciones</th></tr></thead>
      <tbody>@for (t of tenants(); track t.id) {
        <tr>
          <td><strong>{{ t.name }}</strong><div class="muted">{{ t.key }}</div></td>
          <td>{{ t.products.join(', ') }}</td><td>{{ t.members }}</td>
          <td><span class="badge" [class.off]="t.status !== 'Active'">{{ t.status === 'Active' ? 'Activa' : 'Suspendida' }}</span><div class="muted">{{ t.suspendedReason }}</div></td>
          <td class="stack">
            @if (t.status === 'Active') { <button class="btn link" type="button" (click)="setStatus(t, false)">Suspender</button> }
            @else { <button class="btn link" type="button" (click)="setStatus(t, true)">Reactivar</button> }
            <form class="row" (ngSubmit)="inviteAdmin(t)">
              <input [name]="'a' + t.id" type="email" placeholder="correo del administrador" [(ngModel)]="adminEmail[t.id]" aria-label="Correo del administrador" />
              <button class="btn secondary" type="submit">Invitar admin</button>
            </form>
          </td>
        </tr>
      }</tbody>
    </table></div>
    <section class="card mt">
      <h2>Estado de seguridad de productos</h2>
      <p class="muted">Un producto queda "Pendiente" hasta comprobar que valida los tokens del portal (firma, emisor, audiencia, tenant y permiso). Solo los verificados aparecen a los usuarios.</p>
      @for (p of products(); track p.key) {
        <div class="row"><span class="grow">{{ p.name }}</span><span class="badge" [class.off]="p.securityStatus !== 'Verified'">{{ p.securityStatus }}</span>
          <button class="btn link" type="button" (click)="setSecurity(p, p.securityStatus === 'Verified' ? 'Pending' : 'Verified')">{{ p.securityStatus === 'Verified' ? 'Marcar pendiente' : 'Marcar verificado' }}</button></div>
      }
    </section>
  `,
})
export class PlatformTenantsPage {
  private readonly api = inject(Api);
  private readonly reauth = inject(Reauth);
  readonly tenants = signal<Tenant[]>([]);
  readonly products = signal<Product[]>([]);
  readonly message = signal('');
  readonly error = signal('');
  readonly selected = new Set<string>();
  adminEmail: Record<string, string> = {};
  key = '';
  name = '';

  constructor() { void this.load(); }

  async load(): Promise<void> {
    try {
      const [tenants, products] = await Promise.all([this.api.get<Tenant[]>('/api/v1/platform/tenants'), this.api.get<Product[]>('/api/v1/platform/catalog/products')]);
      this.tenants.set(tenants);
      this.products.set(products);
    } catch (e) { this.error.set(problemMessage(e)); }
  }

  toggle(key: string): void { if (this.selected.has(key)) this.selected.delete(key); else this.selected.add(key); }

  private async act(action: () => Promise<unknown>, ok: string): Promise<void> {
    this.message.set(''); this.error.set('');
    try { await this.reauth.run(action); this.message.set(ok); await this.load(); } catch (e) { this.error.set(problemMessage(e)); }
  }

  create(): Promise<void> {
    return this.act(() => this.api.post('/api/v1/platform/tenants', { key: this.key, name: this.name, products: [...this.selected] }).then(() => { this.key = ''; this.name = ''; }), 'Organización creada.');
  }
  setStatus(t: Tenant, active: boolean): Promise<void> {
    const reason = active ? null : 'Suspendida desde la consola de plataforma';
    return this.act(() => this.api.post(`/api/v1/platform/tenants/${t.id}/status`, { active, reason }), active ? 'Organización reactivada.' : 'Organización suspendida: sus sesiones pierden el contexto y sus tokens se revocan.');
  }
  inviteAdmin(t: Tenant): Promise<void> {
    return this.act(() => this.api.post(`/api/v1/platform/tenants/${t.id}/admins`, { email: this.adminEmail[t.id], displayName: null }), 'Invitación enviada.');
  }
  setSecurity(p: Product, status: string): Promise<void> {
    return this.act(() => this.api.put(`/api/v1/platform/catalog/products/${p.key}/security`, { status }), 'Estado actualizado.');
  }
}
