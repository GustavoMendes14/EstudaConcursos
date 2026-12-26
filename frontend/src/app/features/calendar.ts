import { afterNextRender, Component, computed, inject, Injector, OnDestroy, signal } from '@angular/core';
import { DatePipe } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { Api, message } from '../core/api';
import { CalendarContest, CalendarEvent, CalendarEventInput, Job } from '../core/models';
import { JobsPanel } from '../shared/jobs';
import { localDay } from '../core/calendar-dates';
type Entry = CalendarEvent & { contest: CalendarContest };
@Component({ selector: 'app-calendar', imports: [FormsModule, DatePipe, RouterLink, JobsPanel],
  templateUrl: './calendar.html', styleUrl: './calendar.css' })
export class CalendarPage implements OnDestroy {
  private api = inject(Api);
  private injector = inject(Injector);
  contests = signal<CalendarContest[]>([]);
  loading = signal(false); busy = signal(''); error = signal(''); success = signal('');
  contestId = signal(''); search = signal(''); kind = signal(''); period = signal('upcoming');
  today = signal(localDay());
  month = signal(new Date(new Date().getFullYear(), new Date().getMonth(), 1));
  selectedDay = signal('');
  jobs = signal<Job[]>([]);
  private acknowledgedJobs = signal<Job[]>([]);
  activeJobs = computed(() => [...new Map([...this.acknowledgedJobs(), ...this.jobs()].map(job => [job.id, job])).values()]
    .filter(job => ['ExtractNoticeDates', 'AnalyzeNotice'].includes(job.kind) && ['Queued', 'Processing'].includes(job.status)));
  visibleAnalysis = computed(() => this.activeJobs().filter(job => !this.contestId() || job.contestId === this.contestId()));
  editor = signal<CalendarContest | null>(null);
  editingId = ''; draft: CalendarEventInput = this.blank();
  labels: Record<string, string> = { Registration: 'Inscrições', Exemption: 'Isenção', Payment: 'Pagamento', Exam: 'Prova', Results: 'Resultados', Appeal: 'Recursos', Other: 'Outra etapa' };
  kinds = Object.entries(this.labels);
  entries = computed<Entry[]>(() => this.contests().flatMap(contest => contest.events.map(event => ({ ...event, contest }))));
  scoped = computed(() => this.entries().filter(e => (!this.contestId() || e.contest.id === this.contestId()) &&
    (!this.kind() || e.kind === this.kind()) && `${e.title} ${e.contest.title} ${e.contest.role}`.toLocaleLowerCase('pt-BR').includes(this.search().toLocaleLowerCase('pt-BR'))));
  visible = computed(() => this.scoped().filter(e => {
    if (this.selectedDay()) return !!e.startsOn && e.startsOn <= this.selectedDay() && (e.endsOn || e.startsOn) >= this.selectedDay();
    if (this.period() === 'pending') return !e.startsOn;
    if (this.period() === 'past') return !!e.startsOn && (e.endsOn || e.startsOn) < this.today();
    return this.period() === 'all' || !e.startsOn || (e.endsOn || e.startsOn) >= this.today();
  }).sort((a, b) => (a.startsOn || '9999').localeCompare(b.startsOn || '9999') || a.title.localeCompare(b.title)));
  upcoming = computed(() => this.scoped().filter(e => e.startsOn && (e.endsOn || e.startsOn) >= this.today()));
  pending = computed(() => this.scoped().filter(e => !e.startsOn).length);
  nextExam = computed(() => this.upcoming().filter(e => e.kind === 'Exam').sort((a, b) => a.startsOn!.localeCompare(b.startsOn!))[0]);
  nextSeven = computed(() => { const end = new Date(this.today() + 'T12:00:00'); end.setDate(end.getDate() + 7); return this.upcoming().filter(e => e.startsOn! <= localDay(end)).length; });
  days = computed(() => {
    const date = this.month(); const year = date.getFullYear(), month = date.getMonth();
    const offset = (new Date(year, month, 1).getDay() + 6) % 7;
    const count = new Date(year, month + 1, 0).getDate();
    return Array.from({ length: Math.ceil((offset + count) / 7) * 7 }, (_, index) => {
      const number = index - offset + 1;
      if (number < 1 || number > count) return { number: 0, key: '', count: 0 };
      const key = localDay(new Date(year, month, number));
      return { number, key, count: this.scoped().filter(e => e.startsOn && e.startsOn <= key && (e.endsOn || e.startsOn) >= key).length };
    });
  });
  private clock = setInterval(() => this.today.set(localDay()), 60000);
  constructor() { void this.load(); }
  ngOnDestroy(): void { clearInterval(this.clock); }
  receiveJobs(jobs: Job[]): void {
    const received = new Set(jobs.map(job => job.id));
    this.acknowledgedJobs.update(items => items.filter(job => !received.has(job.id)));
    this.jobs.set(jobs);
  }
  activeJob(contestId: string): Job | undefined {
    const jobs = this.activeJobs().filter(job => job.contestId === contestId);
    return jobs.find(job => job.status === 'Processing') ?? jobs[0];
  }
  analysisTitle(job: Job): string { return job.status === 'Processing' ? 'A IA está analisando o edital para identificar as datas do concurso.' : 'Leitura das datas na fila. Aguardando a IA começar a analisar o edital.'; }
  jobContestName(job: Job): string { return this.contests().find(contest => contest.id === job.contestId)?.title ?? 'Seu edital'; }
  async load(): Promise<void> {
    if (this.loading()) return;
    this.loading.set(true); this.error.set('');
    try { this.contests.set(await this.api.get<CalendarContest[]>('/calendar')); }
    catch (e) { this.error.set(message(e)); }
    finally { this.loading.set(false); }
  }
  moveMonth(amount: number): void { const d = this.month(); this.month.set(new Date(d.getFullYear(), d.getMonth() + amount, 1)); this.selectedDay.set(''); }
  resetDay(): void { this.selectedDay.set(''); this.month.set(new Date(new Date().getFullYear(), new Date().getMonth(), 1)); }
  status(event: CalendarEvent): string {
    if (!event.startsOn) return 'A confirmar';
    const end = event.endsOn || event.startsOn;
    if (end < this.today()) return 'Encerrado';
    if (event.startsOn <= this.today()) return end === this.today() ? 'Hoje · último dia' : 'Em andamento';
    const days = Math.round((Date.parse(event.startsOn + 'T12:00:00Z') - Date.parse(this.today() + 'T12:00:00Z')) / 86400000);
    return days === 1 ? 'Amanhã' : `Em ${days} dias`;
  }
  urgent(event: CalendarEvent): boolean { return !!event.startsOn && (event.endsOn || event.startsOn) >= this.today() && ['Hoje · último dia', 'Amanhã', 'Em andamento'].includes(this.status(event)); }
  blank(): CalendarEventInput { return { id: '00000000-0000-0000-0000-000000000000', title: '', kind: 'Exam', startsOn: null, endsOn: null, notes: '' }; }
  edit(contest: CalendarContest, event?: CalendarEvent): void {
    this.editor.set(contest); this.editingId = event?.id ?? '';
    this.draft = event ? { id: event.id, title: event.title, kind: event.kind, startsOn: event.startsOn, endsOn: event.endsOn, notes: event.notes } : this.blank();
    this.error.set(''); this.success.set('');
    afterNextRender(() => document.getElementById('calendar-editor-title')?.focus(), { injector: this.injector });
  }
  async save(): Promise<void> {
    const contest = this.editor(); if (!contest || this.busy()) return;
    this.busy.set('save'); this.error.set('');
    try {
      const event = { ...this.draft, startsOn: this.draft.startsOn || null, endsOn: this.draft.endsOn || null };
      if (event.endsOn && (!event.startsOn || event.endsOn < event.startsOn)) throw new Error('A data final precisa ser igual ou posterior à inicial.');
      const events = contest.events.filter(e => e.id !== this.editingId).map(e => ({ id: e.id, title: e.title, kind: e.kind, startsOn: e.startsOn, endsOn: e.endsOn, notes: e.notes }));
      events.push(event);
      const updated = await this.api.put<CalendarContest>('/calendar/' + contest.id, { revision: contest.revision, events });
      this.contests.update(items => items.map(c => c.id === updated.id ? updated : c));
      this.editor.set(null); this.success.set('Etapa salva na sua agenda.');
    } catch (e) { this.error.set(message(e)); }
    finally { this.busy.set(''); }
  }
  async extract(contest: CalendarContest): Promise<void> {
    if (this.busy() || this.activeJob(contest.id)) return;
    this.busy.set(contest.id); this.error.set(''); this.success.set('');
    try {
      const job = await this.api.post<Job>('/calendar/' + contest.id + '/extract');
      if (job?.id) this.acknowledgedJobs.update(items => [...items.filter(item => item.id !== job.id), job]);
      this.success.set('Leitura das datas solicitada. O andamento aparece no topo da agenda; as datas serão atualizadas automaticamente quando a análise terminar.');
    }
    catch (e) { this.error.set(message(e)); }
    finally { this.busy.set(''); }
  }
}
