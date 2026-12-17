import { ApplicationConfig, inject, provideAppInitializer, provideBrowserGlobalErrorListeners } from '@angular/core';
import { provideHttpClient, withXsrfConfiguration } from '@angular/common/http';
import { provideRouter, withComponentInputBinding } from '@angular/router';
import { routes } from './app.routes';
import { Api } from './core/api';
import { AppearanceStyles } from './core/appearance';

export const appConfig: ApplicationConfig = {
  providers: [
    provideBrowserGlobalErrorListeners(),
    provideRouter(routes, withComponentInputBinding()),
    // Patrón de doble envío: el servidor emite la cookie XSRF-TOKEN y valida la cabecera en cada petición mutante.
    provideHttpClient(withXsrfConfiguration({ cookieName: 'XSRF-TOKEN', headerName: 'X-XSRF-TOKEN' })),
    provideAppInitializer(() => inject(AppearanceStyles).apply()),
    provideAppInitializer(() => inject(Api).csrf().catch(() => undefined)),
  ],
};
