import { DOCUMENT } from '@angular/common';
import { Injectable, inject } from '@angular/core';

@Injectable({ providedIn: 'root' })
export class AppearanceStyles {
  private readonly document = inject(DOCUMENT);
  private revision = 0;

  readonly baseOnly = new URLSearchParams(this.document.location.search).get('tema') === 'base';

  apply(): void {
    if (this.baseOnly) return;

    const id = 'portal-custom-styles';
    const existing = this.document.getElementById(id) as HTMLLinkElement | null;
    const link = existing ?? this.document.createElement('link');
    link.id = id;
    link.rel = 'stylesheet';
    link.href = '/api/v1/appearance/portal.css' + (existing ? `?v=${Date.now()}-${++this.revision}` : '');
    if (!existing) this.document.head.append(link);
  }
}
