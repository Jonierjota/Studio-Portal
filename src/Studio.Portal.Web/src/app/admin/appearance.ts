import { Component, inject, signal } from '@angular/core';
import { Api, problemMessage } from '../core/api';
import { AppearanceStyles } from '../core/appearance';
import { AdminNavigation } from './admin-navigation';

interface StyleFile { id: string; name: string; enabled: boolean; url?: string | null; }

const appearanceUrl = '/api/v1/platform/appearance';

@Component({
  imports: [AdminNavigation],
  host: { class: 'admin-page' },
  template: `
    <div class="page-head">
      <div>
        <h1>Apariencia</h1>
        <p>Administra las hojas CSS que se aplican a todas las pantallas de Studio Portal.</p>
      </div>
      @if (theme.baseOnly) {
        <a class="btn secondary" href="/plataforma/apariencia"><i class="fa-solid fa-palette" aria-hidden="true"></i> Volver al tema publicado</a>
      } @else {
        <a class="btn secondary" href="/plataforma/apariencia?tema=base"><i class="fa-solid fa-eye" aria-hidden="true"></i> Abrir con el tema base</a>
      }
    </div>
    <app-admin-navigation />
    @if (theme.baseOnly) {
      <p class="alert" role="status">Estás viendo el tema base. Los cambios que guardes se aplican al tema publicado.</p>
    }
    @if (message()) { <p class="alert ok" role="status">{{ message() }}</p> }
    @if (error()) { <p class="alert error" role="alert">{{ error() }}</p> }

    <section class="card stack" aria-labelledby="upload-title">
      <h2 id="upload-title">Subir hojas de estilo</h2>
      <p class="muted description">Hasta 12 archivos en total, de 256 KB cada uno y en UTF-8.</p>
      <div class="row upload">
        <label class="grow">Archivos CSS
          <input #picker type="file" accept=".css,text/css" multiple [disabled]="busy()" (change)="select(picker)" />
        </label>
        <button type="button" class="btn" [disabled]="busy() || !selectedCount()" (click)="upload(picker)">
          <i class="fa-solid fa-upload" aria-hidden="true"></i> {{ selectedCount() > 1 ? 'Subir y aplicar ' + selectedCount() + ' archivos' : 'Subir y aplicar' }}
        </button>
      </div>
    </section>

    <form class="card stack mt" aria-labelledby="url-title" (submit)="addUrls($event, urls)">
      <h2 id="url-title">Agregar hojas por URL</h2>
      <label>URL HTTPS, una por línea
        <textarea #urls rows="3" required [disabled]="busy()" placeholder="https://ejemplo.com/tema.css"></textarea>
      </label>
      <div><button class="btn" type="submit" [disabled]="busy()"><i class="fa-solid fa-link" aria-hidden="true"></i> Agregar y aplicar</button></div>
    </form>

    <section class="card mt" aria-labelledby="styles-title" [attr.aria-busy]="busy()">
      <h2 id="styles-title">Hojas de estilo</h2>
      <p class="muted">El portal carga las hojas activas en este orden. Las últimas tienen prioridad cuando los selectores tienen la misma especificidad.</p>
      <div class="table-wrap">
        <table>
          <thead><tr><th scope="col">Orden</th><th scope="col">Archivo</th><th scope="col">Estado</th><th scope="col">Acciones</th></tr></thead>
          <tbody>
            @for (file of files(); track file.id; let index = $index) {
              <tr>
                <td>{{ index + 1 }}</td>
                <td class="filename">
                  {{ file.name }}
                  @if (file.url) { <div><a [href]="file.url" target="_blank" rel="noopener noreferrer">{{ file.url }}</a></div> }
                </td>
                <td><span class="badge" [class.off]="!file.enabled">{{ file.enabled ? 'Activa' : 'Desactivada' }}</span></td>
                <td>
                  <div class="actions">
                    <button class="btn secondary sm" type="button" [disabled]="busy() || index === 0" (click)="move(file, index - 1)" [attr.aria-label]="'Mover arriba ' + file.name"><i class="fa-solid fa-arrow-up" aria-hidden="true"></i> Subir</button>
                    <button class="btn secondary sm" type="button" [disabled]="busy() || index === files().length - 1" (click)="move(file, index + 1)" [attr.aria-label]="'Mover abajo ' + file.name"><i class="fa-solid fa-arrow-down" aria-hidden="true"></i> Bajar</button>
                    <button class="btn secondary sm" type="button" [disabled]="busy()" (click)="toggle(file)"><i class="fa-solid fa-power-off" aria-hidden="true"></i> {{ file.enabled ? 'Desactivar' : 'Activar' }}</button>
                    @if (removeId() === file.id) {
                      <button class="btn danger sm" type="button" [disabled]="busy()" (click)="remove(file)"><i class="fa-solid fa-trash-can" aria-hidden="true"></i> Confirmar eliminación</button>
                      <button class="btn secondary sm" type="button" [disabled]="busy()" (click)="removeId.set(null)"><i class="fa-solid fa-xmark" aria-hidden="true"></i> Cancelar</button>
                    } @else {
                      <button class="btn danger-outline sm" type="button" [disabled]="busy()" (click)="removeId.set(file.id)"><i class="fa-solid fa-trash-can" aria-hidden="true"></i> Eliminar</button>
                    }
                  </div>
                </td>
              </tr>
            } @empty {
              <tr><td colspan="4" class="empty">{{ busy() ? 'Cargando hojas de estilo…' : 'El portal usa el tema base.' }}</td></tr>
            }
          </tbody>
        </table>
      </div>
    </section>
  `,
  styles: `
    .description { margin: 0; }
    .upload { align-items: end; }
    .upload input { max-inline-size: 100%; width: 100%; }
    .upload label { min-inline-size: 0; }
    .filename { overflow-wrap: anywhere; }
    textarea { resize: vertical; }
  `,
})
export class AppearancePage {
  private readonly api = inject(Api);
  protected readonly theme = inject(AppearanceStyles);
  protected readonly files = signal<StyleFile[]>([]);
  protected readonly busy = signal(false);
  protected readonly selectedCount = signal(0);
  protected readonly removeId = signal<string | null>(null);
  protected readonly message = signal('');
  protected readonly error = signal('');

  constructor() { void this.change(() => this.api.get<StyleFile[]>(appearanceUrl)); }

  protected select(picker: HTMLInputElement): void {
    this.selectedCount.set(picker.files?.length ?? 0);
  }

  protected async upload(picker: HTMLInputElement): Promise<void> {
    const form = new FormData();
    for (const file of Array.from(picker.files ?? [])) form.append('files', file);
    if (await this.change(() => this.api.post<StyleFile[]>(appearanceUrl, form), 'Hojas de estilo cargadas y aplicadas.')) {
      picker.value = '';
      this.select(picker);
    }
  }

  protected async addUrls(event: Event, input: HTMLTextAreaElement): Promise<void> {
    event.preventDefault();
    const urls = input.value.split(/\r?\n/).map((url) => url.trim()).filter(Boolean);
    if (await this.change(() => this.api.post<StyleFile[]>(appearanceUrl + '/urls', { urls }), 'Hojas externas agregadas.', false)) {
      input.value = '';
      // Recarga el documento para recibir la política que permite los nuevos orígenes.
      if (!this.theme.baseOnly) window.location.reload();
    }
  }

  protected move(file: StyleFile, position: number): Promise<boolean> {
    return this.change(() => this.api.put<StyleFile[]>(`${appearanceUrl}/${file.id}`, { position }), 'Orden de aplicación actualizado.');
  }

  protected toggle(file: StyleFile): Promise<boolean> {
    return this.change(() => this.api.put<StyleFile[]>(`${appearanceUrl}/${file.id}`, { enabled: !file.enabled }), 'Tema actualizado.');
  }

  protected remove(file: StyleFile): Promise<boolean> {
    return this.change(() => this.api.delete<StyleFile[]>(`${appearanceUrl}/${file.id}`), 'Hoja de estilo eliminada.');
  }

  private async change(request: () => Promise<StyleFile[]>, success?: string, refreshTheme = true): Promise<boolean> {
    if (this.busy()) return false;
    this.error.set('');
    this.message.set('');
    this.busy.set(true);
    try {
      this.files.set(await request());
      this.removeId.set(null);
      if (success) {
        if (refreshTheme) this.theme.apply();
        this.message.set(success);
      }
      return true;
    } catch (error) {
      this.error.set(problemMessage(error));
      return false;
    } finally {
      this.busy.set(false);
    }
  }
}
