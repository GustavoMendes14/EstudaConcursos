import { Component, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Api, Auth, message } from '../core/api';
import { ChatGptState } from '../core/chatgpt';
import { ChatGptProfile, ChatGptStatus } from '../core/models';
@Component({ selector: 'app-ai', imports: [FormsModule], templateUrl: './ai.html' })
export class AiPage {
  private api = inject(Api);
  private auth = inject(Auth);
  state = inject(ChatGptState);
  busy = signal(false);
  busyAction = signal('');
  error = signal('');
  notice = signal('');
  welcome = signal(false);
  selectedModels: Record<string, string> = {};
  constructor() { void this.load(); }
  async load(): Promise<void> {
    try { await this.state.load(); this.loaded(); }
    catch (e) { this.error.set(message(e)); }
  }
  private loaded(): void {
    const status = this.state.status();
    for (const profile of status?.profiles ?? []) this.selectedModels[profile.id] = profile.model ?? '';
    const userId = this.auth.user()?.id;
    if (status?.source === 'ChatGpt' && status.ready && userId) {
      try {
        const key = 'estuda.chatgpt.welcome.' + userId;
        if (!localStorage.getItem(key)) {
          this.welcome.set(true); localStorage.setItem(key, 'shown');
          setTimeout(() => document.getElementById('chatgpt-welcome-dismiss')?.focus());
        }
      } catch { /* O navegador pode desabilitar o armazenamento de preferências. */ }
    }
  }
  async connect(profile?: ChatGptProfile): Promise<void> {
    await this.run(async () => {
      const response = await this.api.post<{ authorizationUrl: string }>('/chatgpt/connect', { profileId: profile?.id ?? null });
      window.location.assign(response.authorizationUrl);
    }, 'connect:' + (profile?.id ?? 'new'));
  }
  async choose(source: 'ChatGpt' | 'ApiKey', profile?: ChatGptProfile): Promise<void> {
    await this.run(async () => {
      this.state.status.set(await this.api.post<ChatGptStatus>('/chatgpt/preferences', {
        source, profileId: profile?.id ?? null, model: profile ? this.selectedModels[profile.id] || null : null,
      }));
      this.loaded();
      this.notice.set(source === 'ChatGpt'
        ? (this.state.status()?.ready ? 'Conexão e modelo selecionados. Usando seu plano ChatGPT.' : 'O plano ChatGPT foi selecionado. Conecte uma conta e escolha um modelo para usar a IA.')
        : 'API key selecionada. As solicitações terão cobrança separada do plano ChatGPT.');
    }, 'choose:' + (profile?.id ?? source));
  }
  async models(profile: ChatGptProfile): Promise<void> {
    await this.run(async () => {
      this.state.status.set(await this.api.post<ChatGptStatus>('/chatgpt/models', { profileId: profile.id }));
      this.loaded();
    }, 'models:' + profile.id);
  }
  async disconnect(profile: ChatGptProfile): Promise<void> {
    await this.run(async () => {
      const result = await this.api.post<{ remoteRevoked: boolean; message: string }>('/chatgpt/disconnect', { profileId: profile.id });
      this.notice.set(result.message);
      await this.state.load(); this.loaded();
    }, 'disconnect:' + profile.id);
  }
  private async run(action: () => Promise<void>, name: string): Promise<void> {
    if (this.busy()) return;
    this.busy.set(true); this.busyAction.set(name); this.error.set(''); this.notice.set('');
    try { await action(); }
    catch (e) { this.error.set(message(e)); }
    finally { this.busy.set(false); this.busyAction.set(''); }
  }
  dismissWelcome(): void { this.welcome.set(false); document.getElementById('chatgpt-connect')?.focus(); }
  welcomeKeys(event: KeyboardEvent): void {
    if (event.key === 'Escape') { event.preventDefault(); this.dismissWelcome(); }
    if (event.key !== 'Tab') return;
    const controls = (event.currentTarget as HTMLElement).querySelectorAll<HTMLElement>('a, button');
    const first = controls[0], last = controls[controls.length - 1];
    if (event.shiftKey && document.activeElement === first) { event.preventDefault(); last.focus(); }
    else if (!event.shiftKey && document.activeElement === last) { event.preventDefault(); first.focus(); }
  }
}
