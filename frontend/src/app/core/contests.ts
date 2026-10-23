import { Injectable, computed, effect, inject, signal } from '@angular/core';
import { Api, Auth } from './api';
import { Notice } from './models';
@Injectable({ providedIn: 'root' })
export class Contests {
  private api = inject(Api);
  private auth = inject(Auth);
  private owner = this.auth.user()?.id;
  items = signal<Notice[]>([]);
  id = signal('');
  selected = computed(() => this.items().find(n => n.id === this.id()));
  constructor() { effect(() => { const owner = this.auth.user()?.id;
    if (owner !== this.owner) { this.owner = owner; this.items.set([]); this.id.set(''); }
  }); }
  private key(): string { return 'estuda.contest.' + (this.auth.user()?.id ?? 'local'); }
  async load(): Promise<void> {
    const user = this.auth.user()?.id;
    if (user !== this.owner) { this.owner = user; this.items.set([]); this.id.set(''); }
    const items = await this.api.get<Notice[]>('/notices');
    if (this.auth.user()?.id !== user) return;
    this.items.set(Array.isArray(items) ? items : []);
    let saved = this.id();
    try { saved ||= localStorage.getItem(this.key()) ?? ''; } catch { /* Preferência opcional. */ }
    this.id.set(saved === 'legacy' ? '' : this.items().some(n => n.id === saved) ? saved : this.items()[0]?.id ?? '');
  }
  choose(id: string): void {
    this.id.set(this.items().some(n => n.id === id) ? id : '');
    try { localStorage.setItem(this.key(), this.id() || 'legacy'); } catch { /* Preferência opcional. */ }
  }
  query(separator = '?'): string { return this.id() ? separator + 'contestId=' + encodeURIComponent(this.id()) : ''; }
}
