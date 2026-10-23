import { Component, computed, inject, OnDestroy, signal } from '@angular/core';
import { DatePipe, DecimalPipe } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { Api, message } from '../core/api';
import { Contests } from '../core/contests';
import { Job, Simulation, SimulationPlan, SimulationSummary, Topic } from '../core/models';
import { ContestPicker } from '../shared/contest-picker';
import { JobsPanel } from '../shared/jobs';
import { OriginBadge } from '../shared/origin-badge';
import { ExplanationContent } from '../shared/explanation-content';

@Component({ selector: 'app-simulations', imports: [OriginBadge, ExplanationContent, FormsModule, DatePipe, DecimalPipe, RouterLink, ContestPicker, JobsPanel],
  templateUrl: './simulations.html', styleUrl: './simulations.css' })
export class SimulationsPage implements OnDestroy {
  private api = inject(Api);
  private route = inject(ActivatedRoute);
  private router = inject(Router);
  contests = inject(Contests);
  simulations = signal<SimulationSummary[]>([]);
  jobs = signal<Job[]>([]);
  topics = signal<Topic[]>([]);
  session = signal<Simulation | null>(null);
  index = signal(0);
  busy = signal(false);
  busyAction = signal('');
  updating = signal(false);
  error = signal('');
  success = signal('');
  loading = signal(true);
  now = signal(Date.now());
  confirmed = false;
  configuring = signal(false);
  statusFilter = signal<'all' | 'Pending' | 'Finished'>('all');
  visibleSimulations = computed(() => this.simulations().filter(s => this.statusFilter() === 'all' || s.status === this.statusFilter()));
  pendingCount = computed(() => this.simulations().filter(s => s.status === 'Pending').length);
  plan: SimulationPlan = { totalQuestions: 0, durationMinutes: 0, sections: [], notes: '' };
  active = computed(() => this.session()?.items[this.index()]);
  answered = computed(() => this.session()?.items.filter(i => i.selectedAlternativeId).length ?? 0);
  remaining = computed(() => {
    const deadline = this.session()?.deadline;
    return deadline ? Math.max(0, Math.ceil((Date.parse(deadline) - this.now()) / 1000)) : null;
  });
  private refreshing = false;
  private timer = setInterval(() => {
    this.now.set(Date.now());
    if (this.remaining() === 0 && !this.session()?.finishedAt && !this.refreshing) {
      const id = this.session()?.id;
      if (id) void this.load(id, true);
    }
  }, 1000);
  private poll = setInterval(() => { if (!this.session()) void this.refresh(); }, 5000);
  constructor() {
    this.route.paramMap.pipe(takeUntilDestroyed()).subscribe(params => {
      const id = params.get('id');
      if (id) void this.load(id);
      else { this.session.set(null); void this.setup(); }
    });
  }
  async setup(): Promise<void> {
    this.loading.set(true);
    try { await this.contests.load(); await this.changeContest(); }
    catch (e) { this.error.set(message(e)); }
    finally { this.loading.set(false); }
  }
  async changeContest(): Promise<void> {
    this.confirmed = false;
    this.configuring.set(false);
    this.plan = { totalQuestions: 0, durationMinutes: 0, sections: [], notes: '' };
    this.error.set(''); this.success.set(''); this.simulations.set([]); this.topics.set([]); this.jobs.set([]);
    const contestId = this.contests.id();
    if (!contestId) return;
    try {
      const [topics, template] = await Promise.all([
        this.api.get<Topic[]>('/topics?contestId=' + contestId),
        this.api.get<SimulationPlan | null>('/simulations/template?contestId=' + contestId),
      ]);
      if (this.contests.id() !== contestId) return;
      this.topics.set(topics);
      if (template) { this.plan = template; this.confirmed = true; this.configuring.set(false); }
      await this.refresh();
    } catch (e) { this.error.set(message(e)); }
  }
  async refresh(manual = false): Promise<void> {
    if (manual && this.updating()) return;
    const contestId = this.contests.id();
    if (!contestId) return;
    if (manual) this.updating.set(true);
    try {
      const [sessions, jobs] = await Promise.all([
        this.api.get<SimulationSummary[]>('/simulations?contestId=' + contestId), this.api.get<Job[]>('/jobs'),
      ]);
      if (this.contests.id() !== contestId) return;
      this.simulations.set(sessions);
      this.jobs.set(jobs.filter(j => j.contestId === contestId && (j.kind === 'AnalyzeSimulation' || j.kind === 'PrepareSimulation')));
      if (!this.confirmed && !this.configuring()) {
        const template = await this.api.get<SimulationPlan | null>('/simulations/template?contestId=' + contestId);
        if (template && this.contests.id() === contestId && !this.configuring()) { this.plan = template; this.confirmed = true; }
      }
    } catch (e) { this.error.set(message(e)); }
    finally { if (manual) this.updating.set(false); }
  }
  async analyze(): Promise<void> {
    await this.run(async () => {
      await this.api.post('/simulations/plan/' + this.contests.id());
      this.success.set('Extração iniciada. Quando concluir, use “Conferir este plano” abaixo.');
      await this.refresh();
    }, 'analyze');
  }
  usePlan(plan: SimulationPlan): void { this.plan = structuredClone(plan); this.confirmed = false; this.configuring.set(true); this.success.set('Plano carregado. Confira as evidências e complete os campos ausentes.'); }
  addSection(): void { this.plan.sections.push({ name: '', count: 1, weight: 1, topicIds: [], page: 0, evidence: '' }); this.confirmed = false; }
  total(): number { return this.plan.sections.reduce((sum, s) => sum + Number(s.count), 0); }
  async generate(withPlan = true): Promise<void> {
    if (withPlan && !this.confirmed) return;
    await this.run(async () => {
      await this.api.post('/simulations', { contestId: this.contests.id(), ...(withPlan ? { plan: this.plan } : {}) });
      this.success.set('Nova prova em geração, com perguntas, alternativas, gabarito e explicações. Quando estiver completa, aparecerá como Pendente para fazer. Cada novo clique cria outra prova.');
      this.configuring.set(false);
      await this.refresh();
    }, withPlan ? 'generate:custom' : 'generate:auto');
  }
  async load(id: string, quiet = false): Promise<void> {
    if (!quiet) { this.loading.set(true); this.index.set(0); }
    this.refreshing = true;
    try {
      this.session.set(await this.api.get<Simulation>('/simulations/' + id));
      this.now.set(Date.now());
    } catch (e) { this.error.set(message(e)); }
    finally { this.loading.set(false); this.refreshing = false; }
  }
  async start(): Promise<void> { const id = this.session()?.id; if (id) await this.run(async () => { this.session.set(await this.api.post<Simulation>('/simulations/' + id + '/start')); }, 'start'); }
  async answer(alternativeId: string): Promise<void> {
    const item = this.active(), session = this.session();
    if (!item || !session || item.selectedAlternativeId || session.finishedAt) return;
    await this.run(async () => {
      this.session.set(await this.api.post<Simulation>('/simulations/' + session.id + '/items/' + item.id + '/answer', { alternativeId }));
    }, 'answer:' + alternativeId);
  }
  async finish(): Promise<void> {
    const id = this.session()?.id;
    if (id) await this.run(async () => { this.session.set(await this.api.post<Simulation>('/simulations/' + id + '/finish')); this.index.set(0); }, 'finish');
  }
  async retake(id: string): Promise<void> {
    await this.run(async () => {
      const next = await this.api.post<Simulation>('/simulations/' + id + '/retake');
      this.index.set(0); this.session.set(next);
      await this.router.navigate(['/simulados', next.id]);
      this.success.set('Nova tentativa pronta. Sua tentativa anterior continua no histórico. Clique em Iniciar simulado quando quiser começar.');
    }, 'retake:' + id);
  }
  optionLetter(id: string | null | undefined): string {
    const index = this.active()?.alternatives.findIndex(a => a.id === id) ?? -1;
    return index >= 0 ? 'ABCDEF'[index] : '—';
  }
  async run(action: () => Promise<void>, name: string): Promise<void> {
    if (this.busy()) return;
    this.busy.set(true); this.busyAction.set(name); this.error.set(''); this.success.set('');
    try { await action(); } catch (e) { this.error.set(message(e)); }
    finally { this.busy.set(false); this.busyAction.set(''); }
  }
  time(seconds: number): string { return Math.floor(seconds / 60) + ':' + String(seconds % 60).padStart(2, '0'); }
  ngOnDestroy(): void { clearInterval(this.timer); clearInterval(this.poll); }
}
