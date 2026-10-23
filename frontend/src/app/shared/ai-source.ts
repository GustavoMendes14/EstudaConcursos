import { Component, effect, inject } from '@angular/core';
import { RouterLink } from '@angular/router';
import { Auth } from '../core/api';
import { ChatGptState } from '../core/chatgpt';
@Component({
  selector: 'app-ai-source', imports: [RouterLink],
  template: `@if (state.status(); as status) {
    <span class="ai-source-note">
      <a routerLink="/ia">{{ status.source === 'ChatGpt' ? (status.ready ? 'Usando plano ChatGPT' : 'Conectar plano ChatGPT') : 'API key · cobrança separada' }}</a>
      @if (status.source === 'ChatGpt') { <a href="https://chatgpt.com/#settings/Usage" target="_blank" rel="noopener noreferrer">Gerenciar uso ↗</a> }
    </span>
  }`,
})
export class AiSource {
  state = inject(ChatGptState);
  private auth = inject(Auth);
  constructor() {
    effect(() => {
      if (this.auth.user()) void this.state.load().catch(() => this.state.status.set(null));
      else this.state.status.set(null);
    });
  }
}
