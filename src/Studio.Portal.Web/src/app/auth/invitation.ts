import { Component, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { Api, problemMessage, takeFragmentToken } from '../core/api';
import { AuthLayout } from './auth-layout';

@Component({
  imports: [FormsModule, RouterLink, AuthLayout],
  template: `
    <app-auth-layout heading="Aceptar invitación" subtitle="Si ya tienes cuenta en el portal, escribe tu contraseña actual.">
      @if (error()) { <div class="alert error" role="alert">{{ error() }}</div> }
      @if (!token) { <div class="alert warn">El enlace no contiene una invitación. Ábrelo desde el correo recibido.</div> }
      @else if (!done()) {
        <form class="stack mt" (ngSubmit)="accept()">
          <label>Nombre para mostrar <input name="name" autocomplete="name" [(ngModel)]="displayName" /></label>
          <label>Contraseña <input name="password" type="password" autocomplete="new-password" required [(ngModel)]="password" /></label>
          <span class="muted">Cuentas nuevas: mínimo 15 caracteres.</span>
          <button class="btn" type="submit" [disabled]="busy()">Aceptar</button>
        </form>
      } @else {
        <div class="alert ok" role="status">Invitación aceptada.</div>
        <p class="mt"><a class="btn" routerLink="/login">Iniciar sesión</a></p>
      }
    </app-auth-layout>
  `,
})
export class InvitationPage {
  private readonly api = inject(Api);
  readonly token = takeFragmentToken();
  displayName = '';
  password = '';
  readonly busy = signal(false);
  readonly done = signal(false);
  readonly error = signal('');

  async accept(): Promise<void> {
    this.busy.set(true);
    this.error.set('');
    try {
      await this.api.post('/api/v1/auth/invitations/accept', { token: this.token, displayName: this.displayName || null, password: this.password });
      this.done.set(true);
    } catch (e) { this.error.set(problemMessage(e)); } finally { this.busy.set(false); this.password = ''; }
  }
}
