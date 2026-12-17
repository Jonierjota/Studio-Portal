import { Component, inject, input, signal } from '@angular/core';
import { DatePipe } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { Api, problemMessage } from '../core/api';
import { SessionStore } from '../core/session';

interface AuditEvent { id: number; occurredAt: string; tenantKey?: string; actorType: string; actor?: string; action: string; resourceType?: string; resourceId?: string; outcome: string; ipAddress?: string; details?: string; }
interface AuditPage { items: AuditEvent[]; total: number; page: number; pageSize: number; }

/** Consulta de auditoría (tenant o plataforma). Los detalles nunca incluyen contraseñas, códigos ni tokens. */
@Component({
  host: { class: 'admin-page' },
  imports: [FormsModule, DatePipe],
  template: `
    <h1>Auditoría</h1>
    <p class="lead">Eventos de seguridad y administración, encadenados para detectar alteraciones.</p>
    @if (error()) { <div class="alert error" role="alert">{{ error() }}</div> }
    @if (chain()) { <div class="alert" [class.ok]="chain()!.valid" [class.error]="!chain()!.valid" role="status">{{ chain()!.valid ? 'Cadena íntegra' : 'Cadena alterada en el evento ' + chain()!.firstInvalidId }} ({{ chain()!.checked }} eventos)</div> }
    <form class="card row admin-filter-bar" (ngSubmit)="search(1)">
      <label>Acción <input name="action" [(ngModel)]="action" placeholder="p. ej. auth.login" /></label>
      <label>Actor <input name="actor" [(ngModel)]="actor" /></label>
      <label>Resultado <select name="outcome" [(ngModel)]="outcome"><option value="">Todos</option><option>Success</option><option>Failure</option><option>Denied</option></select></label>
      <button class="btn" type="submit"><i class="fa-solid fa-magnifying-glass" aria-hidden="true"></i> Buscar</button>
      @if (scope() === 'admin' && store.has('portal.audit.export')) { <a class="btn secondary" href="/api/v1/admin/audit/export" download><i class="fa-solid fa-file-arrow-down" aria-hidden="true"></i> Exportar CSV</a> }
      @if (scope() === 'platform') { <button class="btn secondary" type="button" (click)="verify()"><i class="fa-solid fa-link" aria-hidden="true"></i> Verificar cadena</button> }
    </form>
    <div class="table-wrap mt"><table>
      <thead><tr><th>Fecha</th><th>Actor</th><th>Acción</th><th>Recurso</th><th>Resultado</th><th>Detalles</th></tr></thead>
      <tbody>@for (e of page()?.items ?? []; track e.id) {
        <tr><td>{{ e.occurredAt | date: 'medium' }}</td><td>{{ e.actor }}<div class="muted">{{ e.tenantKey }} {{ e.ipAddress }}</div></td><td>{{ e.action }}</td>
          <td>{{ e.resourceType }} <span class="muted">{{ e.resourceId }}</span></td>
          <td><span class="badge" [class.off]="e.outcome !== 'Success'">{{ e.outcome }}</span></td><td class="muted details">{{ e.details }}</td></tr>
      } @empty { <tr><td colspan="6" class="empty">No se encontraron eventos.</td></tr> }</tbody>
    </table></div>
    <div class="row mt">
      <button class="btn secondary" type="button" [disabled]="(page()?.page ?? 1) <= 1" (click)="search((page()?.page ?? 1) - 1)"><i class="fa-solid fa-chevron-left" aria-hidden="true"></i> Anterior</button>
      <span class="muted">Página {{ page()?.page }} · {{ page()?.total }} eventos</span>
      <button class="btn secondary" type="button" [disabled]="(page()?.page ?? 1) * (page()?.pageSize ?? 50) >= (page()?.total ?? 0)" (click)="search((page()?.page ?? 1) + 1)"><i class="fa-solid fa-chevron-right" aria-hidden="true"></i> Siguiente</button>
    </div>
  `,
  styles: `.details { max-width: 320px; word-break: break-word; font-size: 12px; }`,
})
export class AuditPageComponent {
  protected readonly store = inject(SessionStore);
  private readonly api = inject(Api);
  readonly scope = input<'admin' | 'platform'>('admin');
  readonly page = signal<AuditPage | null>(null);
  readonly chain = signal<{ valid: boolean; checked: number; firstInvalidId?: number } | null>(null);
  readonly error = signal('');
  action = '';
  actor = '';
  outcome = '';

  ngOnInit(): void { void this.search(1); }

  async search(pageNumber: number): Promise<void> {
    this.error.set('');
    try {
      this.page.set(await this.api.get<AuditPage>(`/api/v1/${this.scope()}/audit`, { action: this.action, actor: this.actor, outcome: this.outcome, page: pageNumber }));
    } catch (e) { this.error.set(problemMessage(e)); }
  }

  async verify(): Promise<void> {
    try { this.chain.set(await this.api.get('/api/v1/platform/audit/verify')); } catch (e) { this.error.set(problemMessage(e)); }
  }
}
