import { Component, computed, inject, signal } from '@angular/core';
import { NavigationEnd, Router, RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { Auth, message } from './core/api';
import { AiSource } from './shared/ai-source';
import { ClickFeedback } from './shared/click-feedback';
import { ExamReminder } from './shared/exam-reminder';
@Component({
  selector: 'app-root',
  hostDirectives: [ClickFeedback],
  imports: [RouterOutlet, RouterLink, RouterLinkActive, AiSource, ExamReminder],
  templateUrl: './app.html',
})
export class App {
  auth = inject(Auth);
  private router = inject(Router);
  logoutError = '';
  loggingOut = signal(false);
  menuOpen = signal(false);
  activePath = signal(this.router.url);
  navigationGroups = [
    { label: 'Seu planejamento', paths: ['/', '/editais', '/agenda'] },
    { label: 'Sua prática', paths: ['/estudar', '/simulados', '/temas', '/biblioteca', '/questoes'] },
    { label: 'Seu progresso', paths: ['/historico', '/ia'] },
  ];
  currentPage = computed(() => this.navigation.find(item => item.path !== '/' && this.activePath().startsWith(item.path))?.label ?? 'Visão geral');
  constructor() {
    this.router.events.pipe(takeUntilDestroyed()).subscribe(event => {
      if (event instanceof NavigationEnd) { this.activePath.set(event.urlAfterRedirects); this.menuOpen.set(false); }
    });
  }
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
    { path: '/agenda', label: 'Agenda dos concursos', icon: '◷' },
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
