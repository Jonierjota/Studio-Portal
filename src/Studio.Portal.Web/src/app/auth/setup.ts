import { Component, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { Api, problemMessage, takeFragmentToken } from '../core/api';
import { AuthLayout } from './auth-layout';

/** Instalación: crea el primer administrador con el token de un solo uso que imprime el comando "bootstrap". */
@Component({
  imports: [FormsModule, RouterLink, AuthLayout],
  template: `
    <app-auth-layout heading="Instalación" subtitle="Crea el primer administrador de la plataforma.">
      @if (error()) { <div class="alert error" role="alert">{{ error() }}</div> }
      @if (!done()) {
        <form class="stack mt" (ngSubmit)="submit()">
          <label>Token de instalación <input name="token" autocomplete="off" required [(ngModel)]="token" /></label>
          <label>Correo <input name="email" type="email" autocomplete="username" required [(ngModel)]="email" /></label>
          <label>Nombre <input name="name" autocomplete="name" required [(ngModel)]="displayName" /></label>
          <label>Contraseña <input name="password" type="password" autocomplete="new-password" required minlength="15" [(ngModel)]="password" /></label>
          <button class="btn" type="submit" [disabled]="busy()">Crear administrador</button>
        </form>
      } @else {
        <div class="alert ok" role="status">Administrador creado. Al iniciar sesión deberás activar el segundo factor.</div>
        <p class="mt"><a class="btn" routerLink="/login">Iniciar sesión</a></p>
      }
    </app-auth-layout>
  `,
})
export class SetupPage {
  private readonly api = inject(Api);
  token = takeFragmentToken();
  email = '';
  displayName = '';
  password = '';
  readonly busy = signal(false);
  readonly done = signal(false);
  readonly error = signal('');

  async submit(): Promise<void> {
    this.busy.set(true);
    this.error.set('');
    try {
      await this.api.post('/api/v1/setup/bootstrap', { token: this.token, email: this.email, displayName: this.displayName, password: this.password });
      this.done.set(true);
    } catch (e) { this.error.set(problemMessage(e)); } finally { this.busy.set(false); this.password = ''; }
  }
}
