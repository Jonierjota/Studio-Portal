import { Component, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { Api, problemMessage, takeFragmentToken } from '../core/api';
import { AuthLayout } from './auth-layout';

@Component({
  imports: [FormsModule, RouterLink, AuthLayout],
  template: `
    <app-auth-layout heading="Recuperar acceso" [subtitle]="token ? 'Define una contraseña nueva. Se cerrarán todas tus sesiones.' : 'Te enviaremos un enlace de un solo uso.'">
      @if (message()) { <div class="alert ok" role="status">{{ message() }}</div> }
      @if (error()) { <div class="alert error" role="alert">{{ error() }}</div> }
      @if (!token) {
        <form class="stack mt" (ngSubmit)="request()">
          <label>Correo <input name="email" type="email" autocomplete="username" required [(ngModel)]="email" /></label>
          <button class="btn" type="submit" [disabled]="busy()">Enviar enlace</button>
        </form>
      } @else if (!done()) {
        <form class="stack mt" (ngSubmit)="complete()">
          <label>Contraseña nueva
            <input name="password" type="password" autocomplete="new-password" required minlength="15" [(ngModel)]="password" />
          </label>
          <span class="muted">Mínimo 15 caracteres. Puedes usar una frase.</span>
          <button class="btn" type="submit" [disabled]="busy()">Guardar contraseña</button>
        </form>
      }
      <p class="mt"><a routerLink="/login">Volver a iniciar sesión</a></p>
    </app-auth-layout>
  `,
})
export class RecoveryPage {
  private readonly api = inject(Api);
  readonly token = takeFragmentToken();
  email = '';
  password = '';
  readonly busy = signal(false);
  readonly done = signal(false);
  readonly message = signal('');
  readonly error = signal('');

  async request(): Promise<void> {
    this.busy.set(true);
    try {
      const r = await this.api.post<{ message: string }>('/api/v1/auth/recovery', { email: this.email });
      this.message.set(r.message);
    } catch (e) { this.error.set(problemMessage(e)); } finally { this.busy.set(false); }
  }

  async complete(): Promise<void> {
    this.busy.set(true);
    this.error.set('');
    try {
      await this.api.post('/api/v1/auth/recovery/complete', { token: this.token, password: this.password });
      this.done.set(true);
      this.message.set('Tu contraseña cambió. Ya puedes iniciar sesión.');
    } catch (e) { this.error.set(problemMessage(e)); } finally { this.busy.set(false); this.password = ''; }
  }
}
