import { Component, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { Api, problemMessage } from '../core/api';
import { SessionStore } from '../core/session';
import { AuthLayout } from './auth-layout';
import { navigateAfterLogin, safeReturnUrl } from './return-url';

interface LoginProvider { tenantKey: string; key: string; displayName: string; kind: string; }

const externalErrors: Record<string, string> = {
  EXTERNAL_IDENTITY_REJECTED: 'El proveedor externo no pudo vincularse a una cuenta. Si ya tienes cuenta, inicia sesión y vincula el proveedor desde tu perfil.',
  INVALID_STATE: 'La solicitud de inicio de sesión venció. Intenta de nuevo.',
  external: 'El proveedor externo canceló o rechazó el inicio de sesión.',
};

@Component({
  imports: [FormsModule, RouterLink, AuthLayout],
  template: `
    <app-auth-layout heading="Iniciar sesión" subtitle="Usa tu cuenta del portal o el proveedor de tu organización.">
      @if (error()) { <div class="alert error" role="alert">{{ error() }}</div> }
      @if (step() === 'password') {
        <form class="stack mt" (ngSubmit)="login()">
          <label>Correo
            <input name="email" type="email" autocomplete="username" required [(ngModel)]="email" (blur)="loadProviders()" autofocus />
          </label>
          <label>Contraseña
            <input name="password" type="password" autocomplete="current-password" required [(ngModel)]="password" />
          </label>
          <button class="btn" type="submit" [disabled]="busy()">Ingresar</button>
          <a routerLink="/recuperar">¿Olvidaste tu contraseña?</a>
        </form>
        @if (providers().length) {
          <div class="stack mt">
            <span class="muted">O continúa con</span>
            @for (p of providers(); track p.tenantKey + p.key) {
              <a class="btn secondary" [href]="'/api/v1/auth/external/' + p.tenantKey + '/' + p.key">{{ p.displayName }}</a>
            }
          </div>
        }
      } @else {
        <form class="stack mt" (ngSubmit)="verify()">
          @if (!useRecovery()) {
            <label>Código de verificación
              <input name="code" inputmode="numeric" autocomplete="one-time-code" maxlength="6" required [(ngModel)]="code" autofocus />
            </label>
          } @else {
            <label>Código de recuperación
              <input name="recovery" autocomplete="off" required [(ngModel)]="recoveryCode" />
            </label>
          }
          <button class="btn" type="submit" [disabled]="busy()">Verificar</button>
          <button class="btn link" type="button" (click)="useRecovery.set(!useRecovery())">
            {{ useRecovery() ? 'Usar la aplicación autenticadora' : 'Usar un código de recuperación' }}
          </button>
        </form>
      }
    </app-auth-layout>
  `,
})
export class LoginPage {
  private readonly api = inject(Api);
  private readonly store = inject(SessionStore);
  private readonly router = inject(Router);
  private readonly route = inject(ActivatedRoute);

  email = '';
  password = '';
  code = '';
  recoveryCode = '';
  readonly step = signal<'password' | 'mfa'>('password');
  readonly useRecovery = signal(false);
  readonly busy = signal(false);
  readonly error = signal(externalErrors[this.route.snapshot.queryParamMap.get('error') ?? ''] ?? '');
  readonly providers = signal<LoginProvider[]>([]);

  async loadProviders(): Promise<void> {
    if (!this.email.includes('@')) return;
    try { this.providers.set(await this.api.get<LoginProvider[]>('/api/v1/auth/providers', { email: this.email })); } catch { this.providers.set([]); }
  }

  async login(): Promise<void> {
    await this.submit(() => this.api.post<{ status: string }>('/api/v1/auth/login', { email: this.email, password: this.password }));
    this.password = '';
  }

  async verify(): Promise<void> {
    const body = this.useRecovery() ? { recoveryCode: this.recoveryCode } : { code: this.code };
    await this.submit(() => this.api.post<{ status: string }>('/api/v1/auth/mfa', body));
    this.code = '';
    this.recoveryCode = '';
  }

  private async submit(call: () => Promise<{ status: string }>): Promise<void> {
    this.busy.set(true);
    this.error.set('');
    try {
      const result = await call();
      if (result.status === 'mfa_required') { this.step.set('mfa'); return; }
      await this.api.csrf();
      const me = await this.store.refresh();
      if (result.status === 'mfa_enrollment_required') { await this.router.navigateByUrl('/seguridad/mfa'); return; }
      const returnUrl = safeReturnUrl(this.route.snapshot.queryParamMap.get('returnUrl'));
      navigateAfterLogin(returnUrl, (url) => this.router.navigateByUrl(url), !!me?.activeTenant);
    } catch (e) {
      this.error.set(problemMessage(e));
    } finally {
      this.busy.set(false);
    }
  }
}
