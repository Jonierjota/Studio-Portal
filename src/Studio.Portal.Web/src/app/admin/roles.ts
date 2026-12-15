import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Api, problemMessage } from '../core/api';
import { Reauth } from '../core/reauth';

interface Role { id: string; key: string; name: string; description?: string; isActive: boolean; createdFromTemplate: boolean; permissions: string[]; assignments: number; }
interface Permission { code: string; name: string; productKey?: string; isAdministrative: boolean; productEnabled: boolean; }

@Component({
  imports: [FormsModule],
  template: `
    <h1>Roles y permisos</h1>
    <p class="lead">Los roles agrupan permisos. Los permisos administrativos no se mezclan con los de negocio sin intención explícita.</p>
    @if (message()) { <div class="alert ok" role="status">{{ message() }}</div> }
    @if (error()) { <div class="alert error" role="alert">{{ error() }}</div> }
    <div class="layout">
      <div class="stack">
        <button class="btn secondary" type="button" (click)="edit(null)">Nuevo rol</button>
        @for (r of roles(); track r.id) {
          <button class="card item" type="button" (click)="edit(r)" [class.sel]="draft()?.id === r.id">
            <strong>{{ r.name }}</strong> @if (!r.isActive) { <span class="badge off">Inactivo</span> }
            <div class="muted">{{ r.permissions.length }} permisos · {{ r.assignments }} asignaciones</div>
          </button>
        }
      </div>
      @if (draft(); as d) {
        <form class="card stack" (ngSubmit)="save()">
          <label>Clave <input name="key" required [(ngModel)]="d.key" [disabled]="!!d.id" /></label>
          <label>Nombre <input name="name" required [(ngModel)]="d.name" /></label>
          <label>Descripción <input name="desc" [(ngModel)]="d.description" /></label>
          <label class="check"><input type="checkbox" name="active" [(ngModel)]="d.isActive" /> Activo</label>
          @for (group of groups(); track group.name) {
            <fieldset><legend>{{ group.name }}</legend>
              @for (p of group.items; track p.code) {
                <label class="check"><input type="checkbox" [name]="p.code" [checked]="d.permissions.includes(p.code)" (change)="toggle(p.code)" [disabled]="!p.productEnabled" />
                  {{ p.name }} <span class="muted">{{ p.code }}</span> @if (p.isAdministrative) { <span class="badge">Administrativo</span> }</label>
              }
            </fieldset>
          }
          <div><button class="btn" type="submit">Guardar rol</button></div>
        </form>
      }
    </div>
  `,
  styles: `
    .layout { display: grid; grid-template-columns: 300px 1fr; gap: 16px; align-items: start; }
    .item { text-align: left; font: inherit; cursor: pointer; } .item.sel { border-color: var(--primary); }
    fieldset { border: 1px solid var(--border); border-radius: 6px; display: grid; gap: 4px; } legend { font-weight: 600; padding: 0 4px; }
    @media (max-width: 860px) { .layout { grid-template-columns: 1fr; } }
  `,
})
export class RolesPage {
  private readonly api = inject(Api);
  private readonly reauth = inject(Reauth);
  readonly roles = signal<Role[]>([]);
  readonly catalog = signal<Permission[]>([]);
  readonly draft = signal<Role | null>(null);
  readonly message = signal('');
  readonly error = signal('');
  readonly groups = computed(() => {
    const map = new Map<string, Permission[]>();
    for (const p of this.catalog()) {
      const key = p.isAdministrative ? 'Administración del portal' : p.productKey ?? 'Portal';
      map.set(key, [...(map.get(key) ?? []), p]);
    }
    return [...map.entries()].map(([name, items]) => ({ name, items }));
  });

  constructor() { void this.load(); }

  async load(): Promise<void> {
    try {
      const [roles, catalog] = await Promise.all([this.api.get<Role[]>('/api/v1/admin/roles'), this.api.get<Permission[]>('/api/v1/admin/permissions')]);
      this.roles.set(roles);
      this.catalog.set(catalog);
    } catch (e) { this.error.set(problemMessage(e)); }
  }

  edit(r: Role | null): void {
    this.draft.set(r ? { ...r, permissions: [...r.permissions] } : { id: '', key: '', name: '', description: '', isActive: true, createdFromTemplate: false, permissions: [], assignments: 0 });
  }

  toggle(code: string): void {
    const d = this.draft();
    if (!d) return;
    d.permissions = d.permissions.includes(code) ? d.permissions.filter((x) => x !== code) : [...d.permissions, code];
  }

  async save(): Promise<void> {
    const d = this.draft();
    if (!d) return;
    this.message.set(''); this.error.set('');
    const body = { key: d.key, name: d.name, description: d.description || null, isActive: d.isActive, permissions: d.permissions };
    try {
      await this.reauth.run(() => d.id ? this.api.put(`/api/v1/admin/roles/${d.id}`, body) : this.api.post('/api/v1/admin/roles', body));
      this.message.set('Rol guardado.');
      this.draft.set(null);
      await this.load();
    } catch (e) { this.error.set(problemMessage(e)); }
  }
}
