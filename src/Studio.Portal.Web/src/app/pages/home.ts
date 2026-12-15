import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Api, AppCard, problemMessage } from '../core/api';
import { SessionStore } from '../core/session';

/** Inicio: aplicaciones publicadas que el usuario puede abrir en la organización activa. */
@Component({
  imports: [FormsModule],
  template: `
    <h1>Hola, {{ store.me()?.user?.displayName }}</h1>
    <p class="lead">Aplicaciones disponibles en {{ store.me()?.activeTenant?.name }}.</p>
    <div class="row">
      <label class="grow"><span class="sr-only">Buscar aplicaciones</span>
        <input type="search" placeholder="Buscar aplicaciones…" [ngModel]="query()" (ngModelChange)="query.set($event)" />
      </label>
    </div>
    @if (error()) { <div class="alert error mt" role="alert">{{ error() }}</div> }
    @if (favorites().length) {
      <h2 class="mt">Favoritas</h2>
      <div class="grid">
        @for (app of favorites(); track app.publicationId) {
          <button class="card tile" type="button" (click)="launch(app)"><span class="icon" aria-hidden="true">{{ app.icon }}</span>{{ app.title }}</button>
        }
      </div>
    }
    @if (recents().length) {
      <h2 class="mt">Recientes</h2>
      <div class="grid">
        @for (app of recents(); track app.publicationId) {
          <button class="card tile" type="button" (click)="launch(app)"><span class="icon" aria-hidden="true">{{ app.icon }}</span>{{ app.title }}</button>
        }
      </div>
    }
    <h2 class="mt">Mis aplicaciones</h2>
    <div class="grid">
      @for (app of filtered(); track app.publicationId) {
        <article class="card app">
          <div class="row"><span class="icon" aria-hidden="true">{{ app.icon }}</span><span class="badge">{{ app.productName }}</span><span class="grow"></span>
            <button class="btn link" type="button" (click)="toggleFavorite(app)" [attr.aria-pressed]="app.favorite"
              [attr.aria-label]="(app.favorite ? 'Quitar de favoritas: ' : 'Agregar a favoritas: ') + app.title">{{ app.favorite ? '★' : '☆' }}</button>
          </div>
          <h3>{{ app.title }}</h3>
          <p class="muted">{{ app.applicationName }} · {{ app.category }} · v{{ app.version }}</p>
          <button class="btn" type="button" (click)="launch(app)">Abrir</button>
        </article>
      } @empty {
        <p class="muted">{{ loading() ? 'Cargando…' : 'No hay aplicaciones disponibles para tu rol en esta organización.' }}</p>
      }
    </div>
  `,
  styles: `
    .icon { font-size: 22px; }
    .app h3 { margin: 12px 0 2px; font-size: 15px; }
    .app p { margin: 0 0 12px; }
    .tile { display: flex; gap: 10px; align-items: center; cursor: pointer; font: inherit; text-align: left; }
    .tile:hover { border-color: var(--primary); }
  `,
})
export class HomePage {
  protected readonly store = inject(SessionStore);
  private readonly api = inject(Api);
  readonly apps = signal<AppCard[]>([]);
  readonly query = signal('');
  readonly loading = signal(true);
  readonly error = signal('');
  readonly filtered = computed(() => {
    const q = this.query().trim().toLowerCase();
    return this.apps().filter((a) => !q || `${a.title} ${a.applicationName} ${a.category} ${a.productName}`.toLowerCase().includes(q));
  });
  readonly favorites = computed(() => this.apps().filter((a) => a.favorite));
  readonly recents = computed(() => this.apps().filter((a) => a.lastOpenedAt).sort((a, b) => b.lastOpenedAt!.localeCompare(a.lastOpenedAt!)).slice(0, 4));

  constructor() { void this.load(); }

  async load(): Promise<void> {
    try { this.apps.set(await this.api.get<AppCard[]>('/api/v1/home/apps')); } catch (e) { this.error.set(problemMessage(e)); } finally { this.loading.set(false); }
  }

  /** El servidor resuelve la URL final (destino registrado + ruta relativa); el cliente no la arma. */
  async launch(app: AppCard): Promise<void> {
    try {
      const r = await this.api.post<{ url: string }>(`/api/v1/home/apps/${app.publicationId}/launch`);
      window.location.assign(r.url);
    } catch (e) { this.error.set(problemMessage(e)); await this.load(); }
  }

  async toggleFavorite(app: AppCard): Promise<void> {
    try {
      if (app.favorite) await this.api.delete(`/api/v1/home/apps/${app.publicationId}/favorite`);
      else await this.api.put(`/api/v1/home/apps/${app.publicationId}/favorite`);
      await this.load();
    } catch (e) { this.error.set(problemMessage(e)); }
  }
}
