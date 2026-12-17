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
    <app-auth-layout [branded]="true" heading="Iniciar sesión" subtitle="Usa tu cuenta del portal o el proveedor de tu organización.">
      @if (error()) { <div class="alert error" role="alert">{{ error() }}</div> }
      @if (step() === 'password') {
        <form class="stack mt" (ngSubmit)="login()" [attr.aria-busy]="busy()" ngNativeValidate>
          <label>Correo
            <input name="email" type="email" autocomplete="username" required [(ngModel)]="email" (blur)="loadProviders()" autofocus />
          </label>
          <div>
            <label for="login-password">Contraseña</label>
            <div class="password-field">
              <input id="login-password" name="password" [type]="showPassword() ? 'text' : 'password'"
                     autocomplete="current-password" required [(ngModel)]="password" />
              <button class="password-toggle" type="button" aria-controls="login-password"
                      [attr.aria-label]="showPassword() ? 'Ocultar contraseña' : 'Mostrar contraseña'"
                      (click)="showPassword.update(visible => !visible)">
                {{ showPassword() ? 'Ocultar' : 'Mostrar' }}
              </button>
            </div>
          </div>
          <button class="btn" type="submit" [disabled]="busy()">{{ busy() ? 'Ingresando…' : 'Ingresar' }}</button>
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
        <form class="stack mt" (ngSubmit)="verify()" [attr.aria-busy]="busy()">
          @if (!useRecovery()) {
            <label>Código de verificación
              <input name="code" inputmode="numeric" autocomplete="one-time-code" maxlength="6" required [(ngModel)]="code" autofocus />
            </label>
          } @else {
            <label>Código de recuperación
              <input name="recovery" autocomplete="off" required [(ngModel)]="recoveryCode" />
            </label>
          }
          <button class="btn" type="submit" [disabled]="busy()">{{ busy() ? 'Verificando…' : 'Verificar' }}</button>
          <button class="btn link" type="button" (click)="useRecovery.set(!useRecovery())">
            {{ useRecovery() ? 'Usar la aplicación autenticadora' : 'Usar un código de recuperación' }}
          </button>
        </form>
      }
      <footer class="login-footer">
        <p><strong>¿Problemas para ingresar?</strong> Comuníquese con el administrador de su organización.</p>
        <p>© 2026 DigitalWare. Todos los derechos reservados.</p>
      </footer>
    </app-auth-layout>
  `,
  styles: `
    .password-field { position: relative; margin-block-start: 4px; }
    .password-field input { width: 100%; padding-inline-end: 84px; }
    button[type='submit'] { justify-content: center; }
    .login-footer { margin-top: 24px; padding-top: 14px; border-top: 1px solid var(--border); color: var(--muted); font-size: 13px; }
    .login-footer p { margin: 0; }
    .login-footer p + p { margin-top: 8px; }
    .password-toggle {
      position: absolute;
      inset-inline-end: 4px;
      inset-block: 4px;
      border: 0;
      border-radius: 5px;
      padding-inline: 9px;
      background: transparent;
      color: var(--primary);
      font: inherit;
      font-size: 13px;
      cursor: pointer;
    }
    .password-toggle:hover { background: var(--info-bg); }
    input:focus-visible, button:focus-visible, a:focus-visible {
      outline: 2px solid var(--primary);
      outline-offset: 2px;
    }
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
  readonly showPassword = signal(false);
  readonly busy = signal(false);
  readonly error = signal(externalErrors[this.route.snapshot.queryParamMap.get('error') ?? ''] ?? '');
  readonly providers = signal<LoginProvider[]>([]);

  async loadProviders(): Promise<void> {
    if (!this.email.includes('@')) return;
    try { this.providers.set(await this.api.get<LoginProvider[]>('/api/v1/auth/providers', { email: this.email })); } catch { this.providers.set([]); }
  }

  async login(): Promise<void> {
    if (this.busy()) return;
    await this.submit(() => this.api.post<{ status: string }>('/api/v1/auth/login', { email: this.email, password: this.password }));
    this.password = '';
    this.showPassword.set(false);
  }

  async verify(): Promise<void> {
    if (this.busy()) return;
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
