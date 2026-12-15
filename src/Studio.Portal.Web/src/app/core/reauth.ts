import { Injectable, inject, signal } from '@angular/core';
import { Api, problemCode } from './api';

/** Acciones sensibles: si el servidor responde 428, se pide confirmar la identidad y se reintenta. */
@Injectable({ providedIn: 'root' })
export class Reauth {
  private readonly api = inject(Api);
  readonly open = signal(false);
  private pending: ((ok: boolean) => void) | null = null;

  async run<T>(action: () => Promise<T>): Promise<T> {
    try {
      return await action();
    } catch (error) {
      if (problemCode(error) !== 'REAUTHENTICATION_REQUIRED') throw error;
      const ok = await new Promise<boolean>((resolve) => { this.pending = resolve; this.open.set(true); });
      if (!ok) throw error;
      return action();
    }
  }

  async confirm(password: string, code: string): Promise<void> {
    await this.api.post('/api/v1/auth/reauthenticate', { password, code: code || null });
    this.close(true);
  }

  close(ok: boolean): void {
    this.open.set(false);
    this.pending?.(ok);
    this.pending = null;
  }
}
