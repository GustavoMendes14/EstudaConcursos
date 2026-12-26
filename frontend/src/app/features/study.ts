import { Component, computed, inject, signal, viewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { Api, message } from '../core/api';
import { Capabilities, Job, Origin, StudyItem, StudySession, Topic } from '../core/models';
import { Contests } from '../core/contests';
import { OriginBadge } from '../shared/origin-badge';
import { ContestPicker } from '../shared/contest-picker';
import { JobsPanel } from '../shared/jobs';
import { ExplanationContent } from '../shared/explanation-content';
@Component({
  selector: 'app-study',
  imports: [OriginBadge, FormsModule, RouterLink, ContestPicker, JobsPanel, ExplanationContent],
  templateUrl: './study.html',
  styleUrl: './study.css',
})
export class StudyPage {
  private api = inject(Api);
  contests = inject(Contests);
  private route = inject(ActivatedRoute);
  private router = inject(Router);
  private jobsPanel = viewChild(JobsPanel);
  private topicsRequest = 0;
  private contestVersion = 0;
  private loadedContestId: string | null = null;
  topics = signal<Topic[]>([]);
  topicsLoading = signal(true);
  generating = signal('');
  generationMessage = signal('');
  topicQuery = signal('');
  generationCount = 5;
  readonly generationCounts = Array.from({ length: 20 }, (_, i) => i + 1);
  visibleTopics = computed(() => {
    const query = this.topicQuery().trim().toLocaleLowerCase('pt-BR');
    return this.topics().filter(t => (t.name + ' ' + this.parentName(t)).toLocaleLowerCase('pt-BR').includes(query));
  });
  session = signal<StudySession | null>(null);
  index = signal(0);
  busy = signal(false);
  busyAction = signal('');
  loading = signal(false);
  explaining = signal(false);
  ai = signal(false);
  error = signal('');
  explanationError = signal('');
  reportOpen = signal(false);
  reportReason = '';
  reportMessage = signal('');
  selectedTopics: string[] = [];
  origin: Origin | 'all' = 'AiGenerated';
  count = 10;
  active = computed(() => this.session()?.items[this.index()] ?? null);
  answered = computed(
    () => this.session()?.items.filter((i) => i.selectedAlternativeId !== null).length ?? 0,
  );
  correct = computed(() => this.session()?.items.filter((i) => i.isCorrect === true).length ?? 0);
  constructor() {
    void this.setup();
    this.route.paramMap.pipe(takeUntilDestroyed()).subscribe((params) => {
      const id = params.get('id');
      if (id) void this.load(id);
      else {
        this.session.set(null);
        this.index.set(0);
        this.error.set('');
      }
    });
  }
  async setup(): Promise<void> {
    try {
      await this.contests.load();
      const [, capabilities] = await Promise.all([
        this.refreshTopics(),
        this.api.get<Capabilities>('/capabilities'),
      ]);
      this.ai.set(capabilities.ai);
    } catch (e) {
      this.error.set(message(e));
    }
  }
  async load(id: string): Promise<void> {
    this.loading.set(true);
    this.error.set('');
    try {
      const session = await this.api.get<StudySession>('/study/sessions/' + id);
      this.session.set(session);
      const next = session.items.findIndex((i) => !i.selectedAlternativeId);
      this.index.set(next < 0 ? 0 : next);
    } catch (e) {
      this.error.set(message(e));
    } finally {
      this.loading.set(false);
    }
  }
  selectTopic(id: string): void {
    this.selectedTopics = this.selectedTopics.includes(id)
      ? this.selectedTopics.filter((x) => x !== id)
      : [...this.selectedTopics, id];
  }
  async changeContest(): Promise<void> {
    ++this.contestVersion;
    this.selectedTopics = [];
    this.topics.set([]);
    this.loadedContestId = null;
    this.topicQuery.set('');
    this.error.set('');
    this.generationMessage.set('');
    await this.refreshTopics();
  }
  async refreshTopics(): Promise<void> {
    const request = ++this.topicsRequest, contestId = this.contests.id();
    this.topicsLoading.set(true);
    try {
      const topics = await this.api.get<Topic[]>('/topics' + this.contests.query());
      if (request !== this.topicsRequest || contestId !== this.contests.id()) return;
      this.topics.set(topics);
      this.loadedContestId = contestId;
      this.selectedTopics = this.selectedTopics.filter(id => topics.some(t => t.id === id));
    } catch (e) {
      if (request === this.topicsRequest && contestId === this.contests.id()) this.error.set(message(e));
    } finally {
      if (request === this.topicsRequest) this.topicsLoading.set(false);
    }
  }
  parentName(topic: Topic): string {
    return this.topics().find(t => t.id === topic.parentId)?.name ?? '';
  }
  canGenerate(): boolean {
    return this.ai() && !!this.contests.id() && !!this.contests.selected()?.board?.trim() &&
      !this.topicsLoading() && this.loadedContestId === this.contests.id() && this.topics().length > 0 &&
      Number.isInteger(this.generationCount) && this.generationCount >= 1 && this.generationCount <= 20;
  }
  async generate(topicId?: string): Promise<void> {
    if (!this.canGenerate() || this.generating() || this.busy()) return;
    const topic = this.topics().find(t => t.id === topicId);
    if (topicId && !topic) return;
    const contestId = this.contests.id(), version = this.contestVersion, count = this.generationCount;
    this.generating.set(topicId ?? 'all');
    this.error.set(''); this.generationMessage.set('');
    try {
      await this.api.post<Job>('/questions/generate', {
        topicId: topicId ?? '00000000-0000-0000-0000-000000000000',
        contestId, allTopics: !topicId, board: this.contests.selected()?.board ?? '', count,
      });
      if (version !== this.contestVersion || contestId !== this.contests.id()) return;
      this.selectedTopics = topicId ? [topicId] : [];
      this.origin = 'AiGenerated';
      this.generationMessage.set(topic
        ? `Geração solicitada para “${topic.name}”. Acompanhe o processamento abaixo e comece a sessão quando as questões estiverem disponíveis.`
        : 'Geração solicitada para todos os temas do concurso. Acompanhe cada tema no lote abaixo; as questões salvas já podem ser estudadas.');
      await this.jobsPanel()?.load();
    } catch (e) {
      if (version === this.contestVersion && contestId === this.contests.id()) this.error.set(message(e));
    } finally { this.generating.set(''); }
  }
  async start(): Promise<void> {
    if (this.busy() || this.generating() || this.topicsLoading() || !this.topics().length) return;
    const contestId = this.contests.id(), version = this.contestVersion;
    this.busy.set(true);
    this.busyAction.set('start');
    this.error.set('');
    try {
      const session = await this.api.post<StudySession>('/study/sessions', {
        topicIds: this.selectedTopics,
        origin: this.origin === 'all' ? null : this.origin,
        count: this.count,
        contestId: contestId || null,
      });
      if (version !== this.contestVersion || contestId !== this.contests.id()) return;
      this.session.set(session);
      await this.router.navigate(['/estudar', session.id]);
    } catch (e) {
      if (version === this.contestVersion && contestId === this.contests.id()) this.error.set(message(e));
    } finally {
      this.busy.set(false);
      this.busyAction.set('');
    }
  }
  async answer(alternativeId: string): Promise<void> {
    const item = this.active(),
      session = this.session();
    if (!item || !session || item.selectedAlternativeId || this.busy()) return;
    this.busy.set(true);
    this.busyAction.set('answer:' + alternativeId);
    this.error.set('');
    try {
      const saved = await this.api.post<StudyItem>(
        '/study/sessions/' + session.id + '/items/' + item.id + '/answer',
        { alternativeId },
      );
      this.session.update((current) =>
        current
          ? { ...current, items: current.items.map((i) => (i.id === saved.id ? saved : i)) }
          : current,
      );
    } catch (e) {
      this.error.set(message(e));
    } finally {
      this.busy.set(false);
      this.busyAction.set('');
    }
  }
  navigate(index: number): void {
    if (this.busy()) return;
    this.index.set(index);
    this.explanationError.set('');
    this.reportOpen.set(false);
    this.reportMessage.set('');
  }
  async explain(): Promise<void> {
    const item = this.active(),
      session = this.session();
    if (!item || !session || !item.selectedAlternativeId || this.explaining()) return;
    this.explaining.set(true);
    this.explanationError.set('');
    try {
      const result = await this.api.post<{ explanation: string }>(
        '/study/sessions/' + session.id + '/items/' + item.id + '/explanation' +
          (item.explanation ? '?regenerate=true' : ''),
      );
      this.session.update((current) =>
        current
          ? {
              ...current,
              items: current.items.map((i) =>
                i.id === item.id ? { ...i, explanation: result.explanation } : i,
              ),
            }
          : current,
      );
    } catch (e) {
      this.explanationError.set(message(e));
    } finally {
      this.explaining.set(false);
    }
  }
  async report(): Promise<void> {
    const item = this.active();
    if (!item || this.busy()) return;
    this.busy.set(true);
    this.busyAction.set('report');
    try {
      await this.api.post('/questions/' + item.questionId + '/reports', {
        reason: this.reportReason,
      });
      this.reportMessage.set(
        'Problema registrado. A questão foi retirada das suas próximas sessões para revisão.',
      );
      this.reportOpen.set(false);
      this.reportReason = '';
    } catch (e) {
      this.error.set(message(e));
    } finally {
      this.busy.set(false);
      this.busyAction.set('');
    }
  }
  async restart(): Promise<void> {
    await this.router.navigateByUrl('/estudar');
  }
}
