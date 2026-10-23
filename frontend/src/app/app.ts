import { Component, computed, inject, signal } from '@angular/core';
import { Router, RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { Auth, message } from './core/api';
import { AiSource } from './shared/ai-source';
import { ClickFeedback } from './shared/click-feedback';
@Component({
  selector: 'app-root',
  hostDirectives: [ClickFeedback],
  imports: [RouterOutlet, RouterLink, RouterLinkActive, AiSource],
  templateUrl: './app.html',
})
export class App {
  auth = inject(Auth);
  private router = inject(Router);
  logoutError = '';
  loggingOut = signal(false);
  initials = computed(
    () =>
      this.auth
        .user()
        ?.displayName.split(' ')
        .slice(0, 2)
        .map((x) => x.charAt(0))
        .join('')
        .toUpperCase() ?? '',
  );
  navigation = [
    { path: '/', label: 'Visão geral', icon: '◫' },
    { path: '/estudar', label: 'Hora de estudar', icon: '▷' },
    { path: '/simulados', label: 'Simulados', icon: '◷' },
    { path: '/temas', label: 'Meus temas', icon: '▤' },
    { path: '/biblioteca', label: 'Biblioteca de temas', icon: '▤' },
    { path: '/questoes', label: 'Banco de questões', icon: '▦' },
    { path: '/editais', label: 'Meus concursos', icon: '▧' },
    { path: '/historico', label: 'Meu desempenho', icon: '▥' },
    { path: '/ia', label: 'IA e ChatGPT', icon: '✧' },
  ];
  async logout(): Promise<void> {
    if (this.loggingOut()) return;
    this.loggingOut.set(true);
    try {
      await this.auth.logout();
      await this.router.navigateByUrl('/entrar');
    } catch (e) {
      this.logoutError = message(e);
    } finally { this.loggingOut.set(false); }
  }
}
