import { Component, computed, effect, inject, input, OnDestroy, output, signal } from '@angular/core';
import { DatePipe } from '@angular/common';
import { Api, message } from '../core/api';
import { Job } from '../core/models';
import { Contests } from '../core/contests';
import { GenerationDiagnostics } from './generation-diagnostics';
@Component({ selector: 'app-jobs', imports: [DatePipe, GenerationDiagnostics], templateUrl: './jobs.html' })
export class JobsPanel implements OnDestroy {
  private api = inject(Api);
  private contests = inject(Contests);
  children = signal<Record<string, Job[]>>({});
  mode = input<'questions' | 'notices' | 'simulations' | 'guides' | 'study' | 'calendar'>('questions');
  jobs = signal<Job[]>([]);
  questionsSaved = output<void>();
  jobsUpdated = output<Job[]>();
  error = signal('');
  notice = signal('');
  busyId = signal('');
  controlAction = signal<'pause' | 'resume' | 'cancel' | ''>('');
  updating = signal(false);
  loadingChildren = signal<string[]>([]);
  visible = computed(() =>
    this.jobs().filter((j) =>
      (this.mode() === 'calendar' ? true : this.mode() === 'study' ? (j.contestId ?? '') === this.contests.id() :
        !this.contests.id() || !j.contestId || j.contestId === this.contests.id()) &&
      (this.mode() === 'calendar' ? ['AnalyzeNotice', 'ExtractNoticeDates'].includes(j.kind) : this.mode() === 'study' ? ['GenerateQuestions', 'GenerateAllTopics'].includes(j.kind) :
        this.mode() === 'guides' ? ['GenerateTopicGuide', 'GenerateTopicGuides'].includes(j.kind) : this.mode() === 'simulations' ? ['AnalyzeSimulation','GenerateSimulation','PrepareSimulation'].includes(j.kind) :
        this.mode() === 'notices' ? ['AnalyzeNotice','ResearchContest','ExtractNoticeDates'].includes(j.kind) :
        !['AnalyzeNotice','AnalyzeSimulation','GenerateSimulation','PrepareSimulation','GenerateTopicGuide','GenerateTopicGuides','ExtractNoticeDates'].includes(j.kind)),
    ),
  );
  labels: Record<Job['status'], string> = {
    Queued: 'Na fila',
    Processing: 'Processando',
    Completed: 'Concluído',
    Partial: 'Concluído parcialmente',
    Failed: 'Falhou',
    Paused: 'Pausada',
    Cancelled: 'Cancelada',
  };
  kinds: Record<Job['kind'], string> = {
    AnalyzeNotice: 'Análise de edital',
    ExtractNoticeDates: 'Leitura das datas do edital',
    GenerateQuestions: 'Geração de questões',
    SearchSources: 'Busca de questões por tema',
    GenerateAllTopics: 'Geração para todos os temas',
    ResearchContest: 'Busca de questões por tema do concurso',
    AnalyzeSimulation: 'Plano do simulado a partir do edital',
    GenerateSimulation: 'Geração do simulado',
    GenerateSimulationPart: 'Parte do simulado',
    PrepareSimulation: 'Nova prova a partir do edital',
    GenerateTopicGuide: 'Material de estudo por tema',
    GenerateTopicGuides: 'Materiais para todos os temas',
    ImportExamPdf: 'Importação de prova (PDF)',
  };
  childFilter = signal<'all' | 'attention' | 'active'>('all');
  childLimit = signal(10);
  filteredChildren(items: Job[]): Job[] {
    return items.filter(j => this.childFilter() === 'all' || (this.childFilter() === 'attention'
      ? ['Failed', 'Partial'].includes(j.status) : ['Queued', 'Processing', 'Paused'].includes(j.status)));
  }
  isBatch(job: Job): boolean { return ['GenerateAllTopics', 'ResearchContest', 'GenerateSimulation', 'GenerateTopicGuides'].includes(job.kind); }
  canRetry(job: Job): boolean { return !['Paused', 'Cancelled'].includes(job.status) &&
    (job.status === 'Failed' || (this.isBatch(job) && (job.result?.failed ?? 0) > 0)); }
  isSearch(job: Job): boolean { return ['SearchSources', 'ResearchContest'].includes(job.kind); }
  searchPhase(job: Job): string {
    const phases: Record<string, string> = { searching_questions: 'Localizando questões anteriores',
      extracting_questions: 'Lendo documentos e extraindo questões do tema', verifying_questions: 'Conferindo enunciados e gabaritos oficiais',
      completed: 'Questões salvas no banco', partial: 'Importação parcial de questões', no_questions: 'Nenhuma questão importada' };
    return phases[job.result?.phase ?? ''] ?? '';
  }
  canPause(job: Job): boolean { return this.isSearch(job) && ['Queued', 'Processing'].includes(job.status); }
  canResume(job: Job, parent?: Job): boolean { return this.isSearch(job) && job.status === 'Paused' &&
    parent?.status !== 'Paused' && parent?.status !== 'Cancelled'; }
  canCancel(job: Job): boolean { return this.isSearch(job) && (['Queued', 'Processing', 'Paused', 'Failed'].includes(job.status) ||
    job.kind === 'ResearchContest' && job.status === 'Partial' && (job.result?.failed ?? 0) > 0); }
  async control(job: Job, action: 'pause' | 'resume' | 'cancel'): Promise<void> {
    if (this.busyId()) return;
    this.busyId.set(job.id); this.controlAction.set(action);
    this.error.set(''); this.notice.set('');
    try {
      await this.api.post('/jobs/' + job.id + '/' + action);
      this.notice.set(action === 'pause' ? 'Busca pausada. O progresso salvo foi preservado.' :
        action === 'resume' ? 'Busca retomada a partir do progresso salvo.' : 'Busca cancelada. Questões e fontes já salvas foram preservadas.');
      await this.load();
    } catch (e) { this.error.set(message(e)); }
    finally { this.busyId.set(''); this.controlAction.set(''); }
  }
  private timer = setInterval(() => {
    void this.load();
  }, 5000);
  constructor() {
    effect(() => { this.contests.id(); void this.load(); });
  }
  async load(manual = false): Promise<void> {
    if (manual && this.updating()) return;
    if (manual) this.updating.set(true);
    try {
      const next = await this.api.get<Job[]>('/jobs');
      const previous = new Map(this.jobs().map(j => [j.id, j]));
      const saved = (j?: Job): number => (j?.result?.imported ?? 0) + (j?.result?.accepted ?? 0) + (j?.result?.completed ?? 0);
      const changed = (this.mode() === 'questions' || this.mode() === 'study') && next.some(j =>
        (this.mode() === 'study' ? ['GenerateQuestions', 'GenerateAllTopics'] :
          ['SearchSources', 'ResearchContest', 'GenerateQuestions', 'GenerateAllTopics', 'ImportExamPdf']).includes(j.kind) &&
        (this.mode() !== 'study' || j.contestId === this.contests.id()) && saved(j) > saved(previous.get(j.id)));
      const datesChanged = this.mode() === 'calendar' && next.some(j => ['AnalyzeNotice', 'ExtractNoticeDates'].includes(j.kind) &&
        ['Completed', 'Partial', 'Failed'].includes(j.status) && previous.get(j.id)?.status !== j.status);
      this.jobs.set(next);
      this.jobsUpdated.emit(next);
      if (changed || datesChanged) this.questionsSaved.emit();
      for (const id of Object.keys(this.children())) await this.loadChildren(id);
      this.error.set('');
    } catch (e) {
      this.error.set(message(e));
    } finally { if (manual) this.updating.set(false); }
  }
  async loadChildren(id: string, manual = false): Promise<void> {
    if (manual && this.loadingChildren().includes(id)) return;
    if (manual) this.loadingChildren.update(ids => [...ids, id]);
    try { const job = await this.api.get<Job>('/jobs/' + id); this.children.update(value => ({ ...value, [id]: job.children ?? [] })); }
    catch (e) { this.error.set(message(e)); }
    finally { if (manual) this.loadingChildren.update(ids => ids.filter(value => value !== id)); }
  }
  async retry(job: Job): Promise<void> {
    if (this.busyId()) return;
    this.busyId.set(job.id);
    this.error.set(''); this.notice.set('');
    try {
      await this.api.post('/jobs/' + job.id + '/retry');
      this.notice.set('Nova tentativa agendada. O trabalho já concluído foi preservado.');
      await this.load();
    } catch (e) {
      this.error.set(message(e));
    } finally {
      this.busyId.set('');
    }
  }
  ngOnDestroy(): void {
    clearInterval(this.timer);
  }
}
