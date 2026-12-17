import { Component, inject, signal } from '@angular/core';
import { DatePipe } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { Api, problemMessage } from '../core/api';
import { Reauth } from '../core/reauth';

export interface PolicySettings {
  passwordMinLength: number; passwordMaxLength: number; checkBreachedPasswords: boolean; maxFailedAttempts: number; failureWindowMinutes: number;
  lockoutMinutes: number; mfaRequiredForAdmins: boolean; mfaRequiredForAll: boolean; idleTimeoutMinutes: number; absoluteTimeoutHours: number;
  maxConcurrentSessions: number; recoveryTokenMinutes: number; recoveryRequestsPerHour: number; allowLocalAccounts: boolean; allowSocialLogin: boolean; reauthenticationMinutes: number;
}
interface PolicyView { baseline: PolicySettings; tenantOverride: PolicySettings | null; effective: PolicySettings; baselineVersion?: number; tenantVersion?: number; }
interface HistoryItem { version: number; createdAt: string; createdBy: string; reason: string; restoredFromVersion?: number; }
interface Provider { id: string; key: string; displayName: string; kind: string; status: string; provisioning: string; enforced: boolean; lastTestResult?: string; }

export const numericFields: [keyof PolicySettings, string][] = [
  ['passwordMinLength', 'Longitud mínima de contraseña'], ['maxFailedAttempts', 'Intentos fallidos antes de bloquear'], ['lockoutMinutes', 'Minutos de bloqueo'],
  ['idleTimeoutMinutes', 'Minutos de inactividad'], ['absoluteTimeoutHours', 'Duración máxima de sesión (horas)'], ['maxConcurrentSessions', 'Sesiones simultáneas'],
  ['recoveryTokenMinutes', 'Vigencia del enlace de recuperación (min)'], ['reauthenticationMinutes', 'Reautenticación para acciones sensibles (min)'],
];
export const booleanFields: [keyof PolicySettings, string][] = [
  ['mfaRequiredForAll', 'Exigir MFA a todos'], ['mfaRequiredForAdmins', 'Exigir MFA a administradores'], ['checkBreachedPasswords', 'Rechazar contraseñas filtradas'],
  ['allowLocalAccounts', 'Permitir cuentas locales'], ['allowSocialLogin', 'Permitir cuentas sociales'],
];

/** Centro de seguridad del tenant: política versionada (solo puede reforzar la base) y proveedores de identidad. */
@Component({
  host: { class: 'admin-page' },
  imports: [FormsModule, DatePipe],
  template: `
    <h1>Centro de seguridad</h1>
    <p class="lead">La política de la organización solo puede ser más estricta que la base de la plataforma.</p>
    @if (message()) { <div class="alert ok" role="status">{{ message() }}</div> }
    @if (error()) { <div class="alert error" role="alert">{{ error() }}</div> }
    @if (draft(); as d) {
      <form class="card stack" (ngSubmit)="save()">
        <h2>Política vigente @if (view()?.tenantVersion) { <span class="badge">v{{ view()?.tenantVersion }}</span> }</h2>
        <div class="grid">
          @for (f of numeric; track f[0]) {
            <label>{{ f[1] }} <input type="number" [name]="f[0]" [(ngModel)]="d[f[0]]" />
              <span class="muted">Base: {{ view()?.baseline?.[f[0]] }}</span></label>
          }
        </div>
        <div class="grid admin-policy-options">
          @for (f of booleans; track f[0]) {
            <label class="check"><input type="checkbox" [name]="f[0]" [(ngModel)]="d[f[0]]" /> {{ f[1] }}</label>
          }
        </div>
        <label>Motivo del cambio <input name="reason" required minlength="5" [(ngModel)]="reason" /></label>
        <div><button class="btn" type="submit"><i class="fa-solid fa-floppy-disk" aria-hidden="true"></i> Guardar nueva versión</button></div>
      </form>
    }
    <section class="card mt">
      <h2>Historial</h2>
      <div class="table-wrap"><table>
        <thead><tr><th>Versión</th><th>Fecha</th><th>Autor</th><th>Motivo</th><th></th></tr></thead>
        <tbody>@for (h of history(); track h.version) {
          <tr><td>v{{ h.version }}</td><td>{{ h.createdAt | date: 'short' }}</td><td>{{ h.createdBy }}</td><td>{{ h.reason }}</td>
            <td><button class="btn secondary sm" type="button" (click)="restore(h.version)"><i class="fa-solid fa-rotate-left" aria-hidden="true"></i> Restaurar</button></td></tr>
        }</tbody>
      </table></div>
    </section>
    <section class="card mt">
      <h2>Proveedores de identidad</h2>
      <p class="muted">OIDC, Entra ID, AD FS, Google y Microsoft. Probar antes de activar; exigir el proveedor requiere un administrador de plataforma con MFA.</p>
      <div class="table-wrap"><table>
        <thead><tr><th>Proveedor</th><th>Tipo</th><th>Estado</th><th>Aprovisionamiento</th><th></th></tr></thead>
        <tbody>@for (p of providers(); track p.id) {
          <tr><td>{{ p.displayName }} <span class="muted">{{ p.key }}</span> @if (p.enforced) { <span class="badge">Exigido</span> }</td><td>{{ p.kind }}</td><td>{{ p.status }}</td><td>{{ p.provisioning }}</td>
            <td><div class="actions">
              <button class="btn secondary sm" type="button" (click)="providerAction(p, 'test')"><i class="fa-solid fa-flask" aria-hidden="true"></i> Probar</button>
              @if (p.status === 'Tested') { <button class="btn secondary sm" type="button" (click)="providerAction(p, 'activate')"><i class="fa-solid fa-circle-check" aria-hidden="true"></i> Activar</button> }
              @if (p.status === 'Active') { <button class="btn danger-outline sm" type="button" (click)="providerAction(p, 'disable')"><i class="fa-solid fa-power-off" aria-hidden="true"></i> Desactivar</button> }
            </div></td></tr>
        } @empty { <tr><td colspan="5" class="muted">Sin proveedores configurados.</td></tr> }</tbody>
      </table></div>
    </section>
  `,
})
export class SecurityPage {
  private readonly api = inject(Api);
  private readonly reauth = inject(Reauth);
  readonly numeric = numericFields;
  readonly booleans = booleanFields;
  readonly view = signal<PolicyView | null>(null);
  readonly draft = signal<Record<string, number | boolean> | null>(null);
  readonly history = signal<HistoryItem[]>([]);
  readonly providers = signal<Provider[]>([]);
  readonly message = signal('');
  readonly error = signal('');
  reason = '';

  constructor() { void this.load(); }

  async load(): Promise<void> {
    try {
      const [view, history, providers] = await Promise.all([
        this.api.get<PolicyView>('/api/v1/admin/policy'), this.api.get<HistoryItem[]>('/api/v1/admin/policy/history'),
        this.api.get<Provider[]>('/api/v1/admin/identity-providers').catch(() => [] as Provider[]),
      ]);
      this.view.set(view);
      this.draft.set({ ...(view.effective as unknown as Record<string, number | boolean>) });
      this.history.set(history);
      this.providers.set(providers);
    } catch (e) { this.error.set(problemMessage(e)); }
  }

  private async act(action: () => Promise<unknown>, ok: string): Promise<void> {
    this.message.set(''); this.error.set('');
    try { await this.reauth.run(action); this.message.set(ok); await this.load(); } catch (e) { this.error.set(problemMessage(e)); }
  }

  save(): Promise<void> {
    return this.act(() => this.api.put('/api/v1/admin/policy', { settings: this.draft(), reason: this.reason }).then(() => (this.reason = '')), 'Política guardada como nueva versión.');
  }
  restore(version: number): Promise<void> {
    return this.act(() => this.api.post(`/api/v1/admin/policy/restore/${version}`, { reason: `Restaurar versión ${version}` }), `Versión ${version} restaurada.`);
  }
  providerAction(p: Provider, action: 'test' | 'activate' | 'disable'): Promise<void> {
    const body = action === 'activate' ? { enforce: false } : {};
    return this.act(() => this.api.post(`/api/v1/admin/identity-providers/${p.id}/${action}`, body), 'Proveedor actualizado.');
  }
}
