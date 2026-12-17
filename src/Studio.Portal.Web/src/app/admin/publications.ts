import { Component, inject, signal } from '@angular/core';
import { DatePipe } from '@angular/common';
import { Api, problemMessage } from '../core/api';
import { Reauth } from '../core/reauth';

interface Publication { id: string; environment: string; applicationKey: string; productKey: string; resourceKey: string; status: string; currentVersion?: string;
  title?: string; requiredPermission?: string; versions: string[]; createdAt: string; updatedAt?: string; }

/** Los productos registran publicaciones por API; aquí el tenant las revisa, retira o revierte. */
@Component({
  host: { class: 'admin-page' },
  imports: [DatePipe],
  template: `
    <h1>Publicaciones</h1>
    <p class="lead">Recursos publicados por los productos Studio en esta organización.</p>
    @if (message()) { <div class="alert ok" role="status">{{ message() }}</div> }
    @if (error()) { <div class="alert error" role="alert">{{ error() }}</div> }
    <div class="table-wrap">
      <table>
        <thead><tr><th>Recurso</th><th>Aplicación</th><th>Ambiente</th><th>Versión</th><th>Permiso</th><th>Estado</th><th></th></tr></thead>
        <tbody>
          @for (p of items(); track p.id) {
            <tr>
              <td><strong>{{ p.title }}</strong><div class="muted">{{ p.productKey }} / {{ p.resourceKey }}</div></td>
              <td>{{ p.applicationKey }}</td><td>{{ p.environment }}</td>
              <td>{{ p.currentVersion }}<div class="muted">{{ (p.updatedAt ?? p.createdAt) | date: 'short' }}</div></td>
              <td><code class="inline">{{ p.requiredPermission }}</code></td>
              <td><span class="badge" [class.off]="p.status !== 'Active'">{{ p.status === 'Active' ? 'Activa' : 'Retirada' }}</span></td>
              <td><div class="actions">
                @if (p.status === 'Active') { <button class="btn danger-outline sm" type="button" (click)="retire(p)"><i class="fa-solid fa-box-archive" aria-hidden="true"></i> Retirar</button> }
                @for (v of p.versions; track v) { @if (v !== p.currentVersion) { <button class="btn secondary sm" type="button" (click)="rollback(p, v)"><i class="fa-solid fa-rotate-left" aria-hidden="true"></i> Volver a {{ v }}</button> } }
              </div></td>
            </tr>
          } @empty { <tr><td colspan="7" class="empty">Aún no hay publicaciones.</td></tr> }
        </tbody>
      </table>
    </div>
  `,
  styles: `code.inline { display: inline; padding: 2px 6px; }`,
})
export class PublicationsPage {
  private readonly api = inject(Api);
  private readonly reauth = inject(Reauth);
  readonly items = signal<Publication[]>([]);
  readonly message = signal('');
  readonly error = signal('');
  constructor() { void this.load(); }
  async load(): Promise<void> { try { this.items.set(await this.api.get<Publication[]>('/api/v1/admin/publications')); } catch (e) { this.error.set(problemMessage(e)); } }
  private async act(action: () => Promise<unknown>, ok: string): Promise<void> {
    this.message.set(''); this.error.set('');
    try { await this.reauth.run(action); this.message.set(ok); await this.load(); } catch (e) { this.error.set(problemMessage(e)); }
  }
  retire(p: Publication): Promise<void> { return this.act(() => this.api.post(`/api/v1/admin/publications/${p.id}/retire`), 'Publicación retirada: ya no aparece a los usuarios.'); }
  rollback(p: Publication, version: string): Promise<void> { return this.act(() => this.api.post(`/api/v1/admin/publications/${p.id}/rollback`, { version }), `Versión ${version} restaurada.`); }
}
