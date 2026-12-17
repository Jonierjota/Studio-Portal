import { Component, input } from '@angular/core';

/** Diseño de las pantallas públicas: panel de marca y formulario (patrón visual del login de SAC). */
@Component({
  selector: 'app-auth-layout',
  template: `
    <div class="auth" [class.branded]="branded()">
      <aside class="brand" aria-hidden="true">
        @if (branded()) {
          <span class="brand-orbit"></span>
        }
        <div class="logo">Studio <strong>Portal</strong></div>
        <p>Un solo acceso a las aplicaciones de tu organización.</p>
        <ul>
          <li>Inicio de sesión único para Forms, BI, BRM, Workflow e IA</li>
          <li>Permisos por organización, ambiente y aplicación</li>
          <li>Auditoría de cada cambio de seguridad</li>
        </ul>
        @if (branded()) {
          <p class="brand-credit">Una plataforma de <strong>DigitalWare</strong></p>
        }
      </aside>
      <main class="panel" (pointermove)="moveSpotlight($event)" (pointerleave)="clearSpotlight($event)">
        @if (branded()) {
          <span class="panel-circuit" aria-hidden="true"></span>
          <span class="panel-spotlight" aria-hidden="true"></span>
        }
        <div class="form card">
          @if (branded()) {
            <img class="partner-logo" src="brand/digitalware-logo.png" alt="DigitalWare" width="800" height="261" />
            <p class="mobile-brand">Studio <strong>Portal</strong></p>
          }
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

    .branded { grid-template-columns: minmax(300px, 52%) 1fr; }
    .branded .brand {
      position: relative;
      isolation: isolate;
      overflow: hidden;
      padding: clamp(28px, 5vw, 88px);
      justify-content: flex-end;
      background:
        linear-gradient(145deg, #0a254055, #071529d9 75%, #071529),
        url('/brand/digitalware-edificio.jpg') center 30% / cover,
        #071529;
    }
    .brand-orbit, .brand-orbit::before, .brand-orbit::after {
      position: absolute;
      border: 1px solid #69b9ee55;
      border-radius: 50%;
      pointer-events: none;
    }
    .brand-orbit {
      z-index: -1;
      inset: auto -175px -210px auto;
      width: clamp(340px, 45vw, 580px);
      aspect-ratio: 1;
      box-shadow: inset 0 0 80px #00569d36;
    }
    .brand-orbit::before, .brand-orbit::after { content: ''; }
    .brand-orbit::before { inset: 14%; }
    .brand-orbit::after { inset: 30%; background: radial-gradient(circle, #00569d40, transparent 70%); }
    .branded .logo { font-size: clamp(38px, 5vw, 76px); line-height: 1; letter-spacing: -0.045em; }
    .branded .logo strong { color: #a6d6ff; }
    .branded .brand p { color: #fff; font-size: clamp(17px, 1.6vw, 23px); }
    .branded .brand ul { color: #d7e6f4; gap: 9px; }
    .branded .brand .brand-credit { margin-top: 12px; color: #d7e6f4; font-size: 14px; }
    .branded .panel {
      position: relative;
      isolation: isolate;
      background: radial-gradient(ellipse at top right, #e1effa, transparent 65%), #f4f7fb;
    }
    .panel-circuit, .panel-spotlight { position: absolute; inset: 0; pointer-events: none; z-index: -1; }
    .panel-circuit { background: radial-gradient(circle, #3276a84d 1px, transparent 1.6px) 0 0 / 28px 28px; }
    .panel-spotlight { display: none; opacity: var(--spot-visible, 0); }
    @media (hover: hover) and (pointer: fine) and (prefers-reduced-motion: no-preference) {
      .panel-spotlight {
        display: block;
        background:
          linear-gradient(#00569d40, #00569d40) 0 var(--spot-y, 0px) / 100% 1px no-repeat,
          linear-gradient(#00569d40, #00569d40) var(--spot-x, 0px) 0 / 1px 100% no-repeat,
          radial-gradient(190px circle at var(--spot-x, 0px) var(--spot-y, 0px), #6cb4ee80, transparent);
        transition: opacity 140ms ease-out;
      }
      .panel-spotlight::after {
        content: '';
        position: absolute;
        left: var(--spot-x, 0px);
        top: var(--spot-y, 0px);
        width: 45px;
        height: 45px;
        transform: translate(-50%, -50%);
        border: 1px dashed #00569da1;
        border-radius: 50%;
      }
    }
    .branded .form {
      padding: clamp(22px, 4vw, 40px);
      max-width: 460px;
      background: #fff;
      border-radius: 18px;
      box-shadow: 0 16px 48px #15335714;
      animation: form-enter 360ms ease-out both;
      transition: box-shadow 180ms ease-out;
    }
    .branded .form:focus-within { box-shadow: 0 18px 52px #15335724; }
    .partner-logo { display: block; width: min(170px, 100%); height: auto; margin-bottom: 22px; }
    .mobile-brand { display: none; }
    @keyframes form-enter {
      from { opacity: 0; transform: translateY(8px); }
      to { opacity: 1; transform: translateY(0); }
    }
    @media (max-width: 760px) {
      .branded { grid-template-columns: 1fr; grid-template-rows: auto 1fr; }
      .branded .brand { display: flex; min-height: 145px; padding: 20px; }
      .branded .logo, .branded .brand p, .branded .brand ul { display: none; }
      .branded .brand .brand-credit { display: block; margin-top: 0; }
      .branded .panel { align-items: flex-start; padding: 18px; }
      .brand-orbit { inset-inline-end: -105px; }
      .mobile-brand { display: block; margin: 0 0 6px; color: #305676; }
    }
    @media (prefers-reduced-motion: reduce) {
      .branded .form { animation: none; transition: none; }
    }
  `,
})
export class AuthLayout {
  readonly heading = input.required<string>();
  readonly subtitle = input<string>('');
  readonly branded = input(false);

  moveSpotlight(event: PointerEvent): void {
    if (!this.branded() || event.pointerType !== 'mouse' ||
        !window.matchMedia('(hover: hover) and (pointer: fine) and (prefers-reduced-motion: no-preference)').matches) return;

    const panel = event.currentTarget as HTMLElement;
    const bounds = panel.getBoundingClientRect();
    panel.style.setProperty('--spot-x', `${event.clientX - bounds.left}px`);
    panel.style.setProperty('--spot-y', `${event.clientY - bounds.top}px`);
    panel.style.setProperty('--spot-visible', '1');
  }

  clearSpotlight(event: PointerEvent): void {
    const panel = event.currentTarget as HTMLElement;
    panel.style.removeProperty('--spot-visible');
  }
}
