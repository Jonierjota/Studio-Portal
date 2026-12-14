import { Component, inject, signal } from '@angular/core';
import { Api, problemMessage } from '../core/api';

interface Tool { id: string; productKey: string; productName: string; name: string; icon: string; url: string; }

/** Herramientas de construcción (diseñadores): solo aparecen con el permiso del producto. */
@Component({
  template: `
    <h1>Herramientas</h1>
    <p class="lead">Diseñadores y consolas de los productos Studio habilitados para tu rol.</p>
    @if (error()) { <div class="alert error" role="alert">{{ error() }}</div> }
    <div class="grid">
      @for (t of tools(); track t.id) {
        <a class="card tool" [href]="t.url"><span class="badge">{{ t.productName }}</span><strong>{{ t.name }}</strong></a>
      } @empty { <p class="muted">Tu rol no incluye herramientas de construcción.</p> }
    </div>
  `,
  styles: `.tool { display: flex; flex-direction: column; gap: 8px; text-decoration: none; color: inherit; } .tool:hover { border-color: var(--primary); }`,
})
export class ToolsPage {
  private readonly api = inject(Api);
  readonly tools = signal<Tool[]>([]);
  readonly error = signal('');
  constructor() { this.api.get<Tool[]>('/api/v1/home/tools').then((t) => this.tools.set(t), (e) => this.error.set(problemMessage(e))); }
}
