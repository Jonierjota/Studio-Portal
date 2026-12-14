import { Component, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { DomSanitizer, SafeUrl } from '@angular/platform-browser';
import { Router } from '@angular/router';
import { Api, problemMessage } from '../core/api';
import { SessionStore } from '../core/session';
import { AuthLayout } from './auth-layout';

/** Inscripción del segundo factor (TOTP). El secreto se muestra una sola vez. */
@Component({
  imports: [FormsModule, AuthLayout],
  template: `
    <app-auth-layout heading="Verificación en dos pasos" subtitle="Escanea el código con tu aplicación autenticadora y escribe el código de 6 dígitos.">
      @if (error()) { <div class="alert error" role="alert">{{ error() }}</div> }
      @if (!codes().length) {
        @if (qr()) {
          <div class="stack mt">
            <img [src]="qr()" alt="Código QR para la aplicación autenticadora" width="220" height="220" />
            <details><summary>¿No puedes escanear? Clave manual</summary><code>{{ secret() }}</code></details>
            <form class="stack" (ngSubmit)="confirm()">
              <label>Código <input name="code" inputmode="numeric" autocomplete="one-time-code" maxlength="6" required [(ngModel)]="code" /></label>
              <button class="btn" type="submit" [disabled]="busy()">Activar</button>
            </form>
          </div>
        } @else {
          <button class="btn mt" type="button" (click)="start()" [disabled]="busy()">Comenzar</button>
        }
      } @else {
        <div class="alert ok mt" role="status">Segundo factor activado. Guarda estos códigos de recuperación: cada uno sirve una sola vez y no volverán a mostrarse.</div>
        <code class="mt">{{ codes().join('\\n') }}</code>
        <button class="btn mt" type="button" (click)="continue()">Continuar</button>
      }
    </app-auth-layout>
  `,
})
export class MfaSetupPage {
  private readonly api = inject(Api);
  private readonly store = inject(SessionStore);
  private readonly router = inject(Router);
  private readonly sanitizer = inject(DomSanitizer);
  code = '';
  readonly qr = signal<SafeUrl | null>(null);
  readonly secret = signal('');
  readonly codes = signal<string[]>([]);
  readonly busy = signal(false);
  readonly error = signal('');

  async start(): Promise<void> {
    this.busy.set(true);
    this.error.set('');
    try {
      const r = await this.api.post<{ secret: string; qrSvg: string }>('/api/v1/me/mfa/enroll');
      this.secret.set(r.secret);
      // El SVG lo genera el servidor; se muestra como imagen (data:), nunca como HTML.
      const url = 'data:image/svg+xml;base64,' + btoa(unescape(encodeURIComponent(r.qrSvg)));
      this.qr.set(this.sanitizer.bypassSecurityTrustUrl(url));
    } catch (e) { this.error.set(problemMessage(e)); } finally { this.busy.set(false); }
  }

  async confirm(): Promise<void> {
    this.busy.set(true);
    this.error.set('');
    try {
      const r = await this.api.post<{ recoveryCodes: string[] }>('/api/v1/me/mfa/confirm', { code: this.code });
      this.codes.set(r.recoveryCodes);
      this.secret.set('');
      this.qr.set(null);
      await this.api.csrf();
    } catch (e) { this.error.set(problemMessage(e)); } finally { this.busy.set(false); this.code = ''; }
  }

  async continue(): Promise<void> {
    const me = await this.store.refresh();
    await this.router.navigateByUrl(me?.activeTenant ? '/inicio' : '/organizacion');
  }
}
