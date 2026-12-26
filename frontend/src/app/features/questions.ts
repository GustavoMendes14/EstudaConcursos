import { Component, inject, signal } from '@angular/core';
import { FormsModule, NgForm } from '@angular/forms';
import { Api, message } from '../core/api';
import { Capabilities, Page, Question, Topic } from '../core/models';
import { JobsPanel } from '../shared/jobs';
import { Contests } from '../core/contests';
import { OriginBadge } from '../shared/origin-badge';
import { ContestPicker } from '../shared/contest-picker';
@Component({
  selector: 'app-questions',
  imports: [OriginBadge, FormsModule, JobsPanel, ContestPicker],
  templateUrl: './questions.html',
})
export class QuestionsPage {
  private api = inject(Api);
  contests = inject(Contests);
  allTopics = false;
  topics = signal<Topic[]>([]);
  questions = signal<Page<Question> | null>(null);
  tab = signal<'list' | 'import' | 'generate' | 'research'>('list');
  error = signal('');
  success = signal('');
  busy = signal(false);
  loadingPage = signal<number | null>(null);
  ai = signal(false);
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
      await this.load();
    } catch (e) {
      this.error.set(message(e));
    }
  }
  async load(page = 1): Promise<void> {
    this.loadingPage.set(page);
    try {
      this.questions.set(await this.api.get<Page<Question>>('/questions?page=' + page + this.contests.query('&')));
    } catch (e) {
      this.error.set(message(e));
    } finally { this.loadingPage.set(null); }
  }
  select(tab: 'list' | 'import' | 'generate' | 'research'): void {
    this.tab.set(tab);
    this.error.set('');
    this.success.set('');
  }
  async changeContest(): Promise<void> {
    this.topicId = ''; this.allTopics = false; this.board = this.contests.selected()?.board ?? ''; this.researchBoard = '';
    this.error.set(''); this.success.set('');
    try { this.topics.set(await this.api.get<Topic[]>('/topics' + this.contests.query())); await this.load(); }
    catch (e) { this.error.set(message(e)); }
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
        await this.load();
        this.success.set('Questão salva no seu banco. Você já pode estudá-la.');
      } else {
        await this.api.post(
          this.tab() === 'generate' ? '/questions/generate' : '/questions/research',
          { topicId: this.allTopics ? '00000000-0000-0000-0000-000000000000' : this.topicId,
            contestId: this.contests.id(), allTopics: this.allTopics, board: this.board,
            count: this.tab() === 'research' ? this.researchCount : this.count,
            ...(this.tab() === 'research' ? { boardFilter: this.researchBoard.trim() || null } : {}) },
        );
        this.success.set(this.tab() === 'research'
          ? `Busca agendada somente para a banca ${this.researchBoard.trim() || this.board}, com meta de ${this.researchCount} questões ${this.allTopics ? 'por tema, para todos os temas do concurso' : 'para o tema selecionado'}. Acompanhe os resultados abaixo.`
          : 'Solicitação recebida. Acompanhe o processamento abaixo.');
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
