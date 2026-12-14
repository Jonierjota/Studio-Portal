import { Component, input } from '@angular/core';

/** Diseño de las pantallas públicas: panel de marca y formulario (patrón visual del login de SAC). */
@Component({
  selector: 'app-auth-layout',
  template: `
    <div class="auth">
      <aside class="brand" aria-hidden="true">
        <div class="logo">Studio <strong>Portal</strong></div>
        <p>Un solo acceso a las aplicaciones de tu organización.</p>
        <ul>
          <li>Inicio de sesión único para Forms, BI, BRM, Workflow e IA</li>
          <li>Permisos por organización, ambiente y aplicación</li>
          <li>Auditoría de cada cambio de seguridad</li>
        </ul>
      </aside>
      <main class="panel">
        <div class="form card">
          <h1>{{ heading() }}</h1>
          @if (subtitle()) { <p class="lead">{{ subtitle() }}</p> }
          <ng-content />
        </div>
      </main>
    </div>
  `,
  styles: `
    .auth { min-height: 100vh; display: grid; grid-template-columns: minmax(280px, 42%) 1fr; }
    .brand { background: var(--navy); color: #fff; padding: 48px; display: flex; flex-direction: column; justify-content: center; gap: 16px; }
    .logo { font-size: 28px; letter-spacing: 0.02em; }
    .brand p { color: #c9cfe0; font-size: 16px; margin: 0; }
    .brand ul { color: #c9cfe0; padding-left: 18px; margin: 0; display: grid; gap: 6px; }
    .panel { display: flex; align-items: center; justify-content: center; padding: 24px; }
    .form { width: 100%; max-width: 420px; }
    @media (max-width: 760px) { .auth { grid-template-columns: 1fr; } .brand { display: none; } }
  `,
})
export class AuthLayout {
  readonly heading = input.required<string>();
  readonly subtitle = input<string>('');
}
