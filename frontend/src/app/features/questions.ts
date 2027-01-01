import { DatePipe } from '@angular/common';
import { Component, inject, signal } from '@angular/core';
import { FormsModule, NgForm } from '@angular/forms';
import { Api, message } from '../core/api';
import {
  Capabilities,
  Origin,
  Page,
  Question,
  QuestionBankSummary,
  QuestionDetail,
  QuestionStatusFilter,
  Topic,
} from '../core/models';
import { JobsPanel } from '../shared/jobs';
import { Contests } from '../core/contests';
import { OriginBadge } from '../shared/origin-badge';
import { ContestPicker } from '../shared/contest-picker';

@Component({
  selector: 'app-questions',
  imports: [DatePipe, OriginBadge, FormsModule, JobsPanel, ContestPicker],
  templateUrl: './questions.html',
  styleUrl: './questions.css',
})
export class QuestionsPage {
  private api = inject(Api);
  contests = inject(Contests);
  private listRequest = 0;
  private summaryRequest = 0;
  private detailRequest = 0;

  allTopics = false;
  topics = signal<Topic[]>([]);
  questions = signal<Page<Question> | null>(null);
  summary = signal<QuestionBankSummary | null>(null);
  tab = signal<'list' | 'import' | 'generate' | 'research'>('list');
  error = signal('');
  success = signal('');
  busy = signal(false);
  loadingPage = signal<number | null>(null);
  togglingId = signal<string | null>(null);
  loadingDetailId = signal<string | null>(null);
  editing = signal<QuestionDetail | null>(null);
  ai = signal(false);

  // List filters
  filterStatus = signal<QuestionStatusFilter>('all');
  filterQuery = '';
  filterTopicId = '';
  filterOrigin: Origin | 'all' = 'all';
  filterBoard = '';

  // Import / generate / research fields
  topicId = '';
  board = '';
  count = 5;
  readonly generationCounts = Array.from({ length: 20 }, (_, i) => i + 1);
  researchCount = 10;
  researchBoard = '';
  statement = '';
  alternatives = ['', '', '', '', ''];
  correctIndex = 0;
  exam = '';
  role = '';
  year: number | null = null;
  sourceUrl = '';
  sourceReference = '';
  confirmed = false;

  constructor() {
    void this.initialize();
  }

  async initialize(): Promise<void> {
    try {
      await this.contests.load();
      const [topics, capabilities] = await Promise.all([
        this.api.get<Topic[]>('/topics' + this.contests.query()),
        this.api.get<Capabilities>('/capabilities'),
      ]);
      this.topics.set(topics);
      this.ai.set(capabilities.ai);
      this.board = this.contests.selected()?.board ?? '';
      await Promise.all([this.loadSummary(), this.load(1)]);
    } catch (e) {
      this.error.set(message(e));
    }
  }

  async loadSummary(): Promise<void> {
    const request = ++this.summaryRequest;
    const contestId = this.contests.id();
    try {
      const result = await this.api.get<QuestionBankSummary>('/questions/summary' + this.contests.query());
      if (request !== this.summaryRequest || contestId !== this.contests.id()) return;
      if (result && typeof result.total === 'number') this.summary.set(result);
    } catch {
      if (request === this.summaryRequest && contestId === this.contests.id()) this.summary.set(null);
    }
  }

  async load(page = 1): Promise<void> {
    const request = ++this.listRequest;
    const contestId = this.contests.id();
    this.loadingPage.set(page);
    try {
      const params = new URLSearchParams();
      params.set('page', String(page));
      if (contestId) params.set('contestId', contestId);
      const q = this.filterQuery.trim();
      if (q) params.set('q', q);
      if (this.filterTopicId) params.set('topicId', this.filterTopicId);
      if (this.filterOrigin !== 'all') params.set('origin', this.filterOrigin);
      const b = this.filterBoard.trim();
      if (b) params.set('board', b);
      if (this.filterStatus() !== 'all') params.set('status', this.filterStatus());

      const result = await this.api.get<Page<Question>>('/questions?' + params.toString());
      if (request !== this.listRequest || contestId !== this.contests.id()) return;
      this.questions.set(result);
    } catch (e) {
      if (request === this.listRequest && contestId === this.contests.id()) this.error.set(message(e));
    } finally {
      if (request === this.listRequest) this.loadingPage.set(null);
    }
  }

  hasActiveFilters(): boolean {
    return (
      this.filterStatus() !== 'all' ||
      this.filterQuery.trim().length > 0 ||
      this.filterTopicId.length > 0 ||
      this.filterOrigin !== 'all' ||
      this.filterBoard.trim().length > 0
    );
  }

  async setStatusFilter(status: QuestionStatusFilter): Promise<void> {
    this.filterStatus.set(status);
    this.error.set('');
    await this.load(1);
  }

  async applyFilters(): Promise<void> {
    this.error.set('');
    await this.load(1);
  }

  async clearFilters(): Promise<void> {
    this.filterStatus.set('all');
    this.filterQuery = '';
    this.filterTopicId = '';
    this.filterOrigin = 'all';
    this.filterBoard = '';
    this.error.set('');
    await this.load(1);
  }

  select(tab: 'list' | 'import' | 'generate' | 'research'): void {
    this.tab.set(tab);
    this.error.set('');
    this.success.set('');
  }

  async changeContest(): Promise<void> {
    ++this.detailRequest;
    this.editing.set(null);
    this.loadingDetailId.set(null);
    this.topicId = '';
    this.allTopics = false;
    this.board = this.contests.selected()?.board ?? '';
    this.researchBoard = '';
    this.filterStatus.set('all');
    this.filterQuery = '';
    this.filterTopicId = '';
    this.filterOrigin = 'all';
    this.filterBoard = '';
    this.questions.set(null);
    this.summary.set(null);
    this.error.set('');
    this.success.set('');
    try {
      this.topics.set(await this.api.get<Topic[]>('/topics' + this.contests.query()));
      await Promise.all([this.loadSummary(), this.load(1)]);
    } catch (e) {
      this.error.set(message(e));
    }
  }

  async refreshAfterJobs(): Promise<void> {
    await Promise.all([
      this.loadSummary(),
      this.load(this.questions()?.page ?? 1),
      this.refreshTopics(),
    ]);
  }

  async refreshTopics(): Promise<void> {
    const contestId = this.contests.id();
    try {
      const result = await this.api.get<Topic[]>('/topics' + this.contests.query());
      if (contestId === this.contests.id()) this.topics.set(result);
    } catch {
      // Keep existing topics list on background refresh failure
    }
  }

  async openEditor(id: string): Promise<void> {
    const request = ++this.detailRequest;
    const contestId = this.contests.id();
    this.loadingDetailId.set(id);
    this.error.set('');
    this.success.set('');
    try {
      const detail = await this.api.get<QuestionDetail>('/questions/' + id);
      if (request !== this.detailRequest || contestId !== this.contests.id()) return;
      this.editing.set(detail);
    } catch (e) {
      if (request === this.detailRequest && contestId === this.contests.id()) this.error.set(message(e));
    } finally {
      if (request === this.detailRequest) this.loadingDetailId.set(null);
    }
  }

  async toggleAvailability(q: Question): Promise<void> {
    if (this.togglingId()) return;
    if (!q.available && q.origin === 'PreviousExam') {
      await this.openEditor(q.id);
      return;
    }
    this.togglingId.set(q.id);
    this.error.set('');
    this.success.set('');
    try {
      await this.api.post<Question>('/questions/' + q.id + '/availability', { available: !q.available });
      this.success.set(
        q.available
          ? 'Questão marcada como Em revisão e retirada das novas sessões.'
          : 'Questão reativada e disponível para estudo.',
      );
      await Promise.all([this.loadSummary(), this.load(this.questions()?.page ?? 1), this.refreshTopics()]);
    } catch (e) {
      this.error.set(message(e));
    } finally {
      this.togglingId.set(null);
    }
  }

  async submit(form: NgForm): Promise<void> {
    if (form.invalid || this.busy() || !this.contests.id()) return;
    this.busy.set(true);
    this.error.set('');
    this.success.set('');
    try {
      if (this.tab() === 'import') {
        await this.api.post('/questions/import', {
          statement: this.statement,
          alternatives: this.alternatives,
          correctIndex: this.correctIndex,
          topicIds: [this.topicId],
          board: this.board,
          exam: this.exam,
          role: this.role,
          year: this.year,
          sourceUrl: this.sourceUrl,
          sourceReference: this.sourceReference,
          officialAnswerConfirmed: this.confirmed,
          contestId: this.contests.id(),
        });
        this.statement = '';
        this.alternatives = ['', '', '', '', ''];
        this.confirmed = false;
        this.tab.set('list');
        await Promise.all([this.loadSummary(), this.load(1), this.refreshTopics()]);
        this.success.set('Questão salva no seu banco. Você já pode estudá-la.');
      } else {
        await this.api.post(
          this.tab() === 'generate' ? '/questions/generate' : '/questions/research',
          {
            topicId: this.allTopics ? '00000000-0000-0000-0000-000000000000' : this.topicId,
            contestId: this.contests.id(),
            allTopics: this.allTopics,
            board: this.board,
            count: this.tab() === 'research' ? this.researchCount : this.count,
            ...(this.tab() === 'research' ? { boardFilter: this.researchBoard.trim() || null } : {}),
          },
        );
        this.success.set(
          this.tab() === 'research'
            ? `Busca agendada somente para a banca ${this.researchBoard.trim() || this.board}, com meta de ${this.researchCount} questões ${this.allTopics ? 'por tema, para todos os temas do concurso' : 'para o tema selecionado'}. Acompanhe os resultados abaixo.`
            : 'Solicitação recebida. Acompanhe o processamento abaixo.',
        );
      }
    } catch (e) {
      this.error.set(message(e));
    } finally {
      this.busy.set(false);
    }
  }

  addOption(): void {
    if (this.alternatives.length < 6) this.alternatives.push('');
  }

  removeOption(): void {
    if (this.alternatives.length > 2) {
      this.alternatives.pop();
      if (this.correctIndex >= this.alternatives.length) this.correctIndex = 0;
    }
  }
}
