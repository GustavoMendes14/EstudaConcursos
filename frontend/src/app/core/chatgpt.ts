import { Injectable, inject, signal } from '@angular/core';
import { Api, Auth } from './api';
import { ChatGptStatus } from './models';
@Injectable({ providedIn: 'root' })
export class ChatGptState {
  private api = inject(Api);
  private auth = inject(Auth);
  status = signal<ChatGptStatus | null>(null);
  async load(): Promise<void> {
    const userId = this.auth.user()?.id;
    if (!userId) { this.status.set(null); return; }
    const status = await this.api.get<ChatGptStatus>('/chatgpt');
    if (this.auth.user()?.id === userId) this.status.set(status);
  }
}
