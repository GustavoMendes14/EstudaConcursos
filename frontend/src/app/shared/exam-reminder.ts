import { Component, computed, effect, inject, OnDestroy, signal, untracked } from '@angular/core';
import { DatePipe } from '@angular/common';
import { RouterLink } from '@angular/router';
import { Api, Auth } from '../core/api';
import { CalendarContest, CalendarEvent } from '../core/models';
import { daysUntilDate, localDay } from '../core/calendar-dates';

export interface UpcomingExam { contest: CalendarContest; event: CalendarEvent; days: number; ongoing: boolean; }
export function upcomingExams(contests: CalendarContest[], today: string): UpcomingExam[] {
  return contests.flatMap(contest => contest.events.flatMap(event => {
    if (event.kind !== 'Exam' || !event.startsOn) return [];
    let days = daysUntilDate(event.startsOn, today);
    const ongoing = days < 0 && !!event.endsOn && daysUntilDate(event.endsOn, today) >= 0;
    if (ongoing) days = 0;
    return Number.isFinite(days) && days >= 0 && days <= 7 ? [{ contest, event, days, ongoing }] : [];
  })).sort((a, b) => a.days - b.days || a.contest.title.localeCompare(b.contest.title) || a.event.title.localeCompare(b.event.title));
}

@Component({ selector: 'app-exam-reminder', imports: [DatePipe, RouterLink], styleUrl: './exam-reminder.css', template: `
  @if (reminders().length) {
    <aside class="exam-reminders" aria-label="Avisos de provas próximas" role="status" aria-live="polite">
      <div class="reminder-heading"><span class="reminder-label">ATENÇÃO À SUA AGENDA</span><a routerLink="/agenda" class="text-link">Conferir datas e edital →</a></div>
      @for (reminder of reminders().slice(0, 3); track reminder.event.id) {
        <article class="exam-reminder" [class.exam-today]="reminder.days === 0">
          <div class="reminder-count"><strong>{{reminder.days === 0 ? 'Hoje' : reminder.days === 1 ? 'Amanhã' : reminder.days + ' dias'}}</strong><span>{{reminder.ongoing ? 'em andamento' : 'para a prova'}}</span></div>
          <div class="reminder-content"><h2>{{headline(reminder)}}</h2><p><strong>{{reminder.contest.title}}</strong>@if (reminder.contest.role) { · {{reminder.contest.role}} }</p><small>{{reminder.event.title}} · {{reminder.event.startsOn | date:'dd/MM/yyyy':'UTC'}}@if (reminder.event.endsOn) { a {{reminder.event.endsOn | date:'dd/MM/yyyy':'UTC'}} }</small></div>
        </article>
      }
      @if (reminders().length > 3) { <p class="reminder-more">Mais {{reminders().length - 3}} etapa(s) de prova próxima(s). Veja todas na agenda.</p> }
      <p class="reminder-footnote">Confira o horário e o local no edital ou na convocação oficial.</p>
    </aside>
  }
` })
export class ExamReminder implements OnDestroy {
  private api = inject(Api);
  private auth = inject(Auth);
  private contests = signal<CalendarContest[]>([]);
  today = signal(localDay());
  reminders = computed(() => upcomingExams(this.contests(), this.today()));
  private generation = 0;
  private pendingGeneration: number | null = null;
  private timer = setInterval(() => { this.today.set(localDay()); void this.refresh(); }, 60000);
  constructor() {
    effect(() => {
      const owner = this.auth.user()?.id;
      untracked(() => {
        this.generation++; this.pendingGeneration = null; this.contests.set([]);
        if (owner) void this.refresh();
      });
    });
  }
  headline(reminder: UpcomingExam): string {
    if (reminder.ongoing) return 'Sua etapa de prova está em andamento';
    return reminder.days === 0 ? 'Sua prova é hoje' : reminder.days === 1 ? 'Sua prova é amanhã' : `Sua prova está chegando: faltam ${reminder.days} dias`;
  }
  async refresh(): Promise<void> {
    const owner = this.auth.user()?.id;
    const generation = this.generation;
    if (!owner || this.pendingGeneration === generation) return;
    this.pendingGeneration = generation;
    try {
      const contests = await this.api.get<CalendarContest[]>('/calendar');
      if (generation === this.generation && this.auth.user()?.id === owner) this.contests.set(contests);
    } catch {
      // A stale date should not keep appearing as a current deadline after a failed refresh.
      if (generation === this.generation) this.contests.set([]);
    } finally { if (this.pendingGeneration === generation) this.pendingGeneration = null; }
  }
  ngOnDestroy(): void { clearInterval(this.timer); this.generation++; }
}
