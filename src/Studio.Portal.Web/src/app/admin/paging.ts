import { Component, computed, input, model } from '@angular/core';

/** Paginación de tablas administrativas (mismo comportamiento que la configuración de SAC: 10/25/50 filas y ventana de 5 páginas). */
@Component({
  selector: 'app-pager',
  template: `
    <div class="pager">
      <span>{{ from() }}–{{ to() }} de {{ total() }}</span>
      <div class="pages">
        <button type="button" (click)="page.set(current() - 1)" [disabled]="current() <= 1" aria-label="Página anterior">‹</button>
        @for (p of pages(); track p) {
          <button type="button" [class.active]="p === current()" (click)="page.set(p)" [attr.aria-current]="p === current() ? 'page' : null">{{ p }}</button>
        }
        <button type="button" (click)="page.set(current() + 1)" [disabled]="current() >= totalPages()" aria-label="Página siguiente">›</button>
      </div>
      <label class="check">Filas
        <select [value]="size()" (change)="size.set(+$any($event.target).value); page.set(1)">
          <option value="10">10</option><option value="25">25</option><option value="50">50</option>
        </select>
      </label>
    </div>
  `,
})
export class Pager {
  readonly total = input.required<number>();
  readonly page = model(1);
  readonly size = model(10);
  readonly totalPages = computed(() => Math.max(1, Math.ceil(this.total() / this.size())));
  readonly current = computed(() => Math.min(this.page(), this.totalPages()));
  readonly from = computed(() => (this.total() ? (this.current() - 1) * this.size() + 1 : 0));
  readonly to = computed(() => Math.min(this.total(), this.current() * this.size()));
  readonly pages = computed(() => {
    const total = this.totalPages();
    const start = Math.max(1, Math.min(this.current() - 2, total - 4));
    return Array.from({ length: Math.min(5, total) }, (_, i) => start + i);
  });
}

export function pageOf<T>(items: T[], page: number, size: number): T[] {
  const pages = Math.max(1, Math.ceil(items.length / size));
  const current = Math.min(page, pages);
  return items.slice((current - 1) * size, current * size);
}

export function initials(name: string): string {
  return name.split(/\s+/).filter(Boolean).slice(0, 2).map((x) => x[0]).join('').toUpperCase();
}

export const scopeLabels: Record<string, string> = {
  Tenant: 'Toda la organización', Environment: 'Ambiente', Application: 'Aplicación', Project: 'Proyecto', Resource: 'Recurso',
};
