import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { App } from './app';
import { safeReturnUrl } from './auth/return-url';
import { problemMessage } from './core/api';
import { HttpErrorResponse } from '@angular/common/http';

describe('App', () => {
  it('se crea', async () => {
    await TestBed.configureTestingModule({ imports: [App], providers: [provideRouter([])] }).compileComponents();
    expect(TestBed.createComponent(App).componentInstance).toBeTruthy();
  });
});

describe('safeReturnUrl', () => {
  it('acepta rutas relativas del portal', () => {
    expect(safeReturnUrl('/inicio')).toBe('/inicio');
    expect(safeReturnUrl('/connect/authorize?client_id=x')).toBe('/connect/authorize?client_id=x');
  });
  it('rechaza redirecciones abiertas', () => {
    for (const bad of ['https://evil.test', '//evil.test', '/\\evil.test', 'javascript:alert(1)', '', null]) expect(safeReturnUrl(bad)).toBeNull();
  });
});

describe('problemMessage', () => {
  it('usa el título del problema del servidor', () => {
    const error = new HttpErrorResponse({ status: 400, error: { title: 'La contraseña no cumple la política.', status: 400, errors: ['Mínimo 15 caracteres.'] } });
    expect(problemMessage(error)).toBe('La contraseña no cumple la política. Mínimo 15 caracteres.');
  });
  it('mensaje genérico sin detalles internos', () => {
    expect(problemMessage(new Error('stack interno'))).toBe('Ocurrió un error inesperado. Intenta de nuevo.');
  });
});
