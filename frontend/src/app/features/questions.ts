import { DatePipe } from '@angular/common';
import { Component, effect, ElementRef, inject, signal, viewChild } from '@angular/core';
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
  UpdateQuestionPayload,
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
  private topicsRequest = 0;
  private editorSection = viewChild<ElementRef<HTMLElement>>('editorSection');
  private jobsPanel = viewChild(JobsPanel);
  private pdfExamInput = viewChild<ElementRef<HTMLInputElement>>('pdfExamInput');
  private pdfAnswerInput = viewChild<ElementRef<HTMLInputElement>>('pdfAnswerInput');

  allTopics = false;
  topics = signal<Topic[]>([]);
  questions = signal<Page<Question> | null>(null);
  summary = signal<QuestionBankSummary | null>(null);
  tab = signal<'list' | 'import' | 'import-pdf' | 'generate' | 'research'>('list');
  error = signal('');
  success = signal('');
  busy = signal(false);
  loadingPage = signal<number | null>(null);
  togglingId = signal<string | null>(null);
  loadingDetailId = signal<string | null>(null);
  editing = signal<QuestionDetail | null>(null);
  savingEdit = signal(false);
  deletingEdit = signal(false);
  confirmDelete = signal(false);
  editError = signal('');
  ai = signal(false);

  // Edit form fields
  editStatement = '';
  editAlternatives: string[] = [];
  editCorrectIndex = 0;
  editTopicIds: string[] = [];
  editBoard = '';
  editExam = '';
  editRole = '';
  editYear: number | null = null;
  editSourceUrl = '';
  editSourceReference = '';
  editRationale = '';
  editAvailable = true;
  editOfficialConfirmed = false;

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

  // Batch exam PDF import fields
  readonly maxPdfBytes = 15 * 1024 * 1024;
  pdfExamFile: File | null = null;
  pdfAnswerFile: File | null = null;
  pdfAutoClassify = true;
  pdfTopicId = '';
  pdfBoard = '';
  pdfExam = '';
  pdfRole = '';
  pdfYear: number | null = null;
  pdfSourceUrl = '';
  pdfConfirmed = false;
  pdfFileError = signal('');

  constructor() {
    effect(() => {
      const detail = this.editing();
      const el = this.editorSection()?.nativeElement;
      if (!detail || !el) return;
      const reduced = typeof window !== 'undefined' && window.matchMedia?.('(prefers-reduced-motion: reduce)').matches;
      el.scrollIntoView?.({ behavior: reduced ? 'auto' : 'smooth', block: 'start' });
      el.focus?.({ preventScroll: true });
    });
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
      this.pdfBoard = this.board;
      this.pdfRole = this.contests.selected()?.role ?? '';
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

  select(tab: 'list' | 'import' | 'import-pdf' | 'generate' | 'research'): void {
    this.tab.set(tab);
    if (tab !== 'list') this.closeEditor();
    this.error.set('');
    this.success.set('');
    this.pdfFileError.set('');
  }

  async changeContest(): Promise<void> {
    this.closeEditor();
    const request = ++this.topicsRequest;
    const contestId = this.contests.id();
    this.topicId = '';
    this.allTopics = false;
    this.board = this.contests.selected()?.board ?? '';
    this.pdfBoard = this.board;
    this.pdfRole = this.contests.selected()?.role ?? '';
    this.pdfExam = '';
    this.pdfYear = null;
    this.pdfSourceUrl = '';
    this.pdfAutoClassify = true;
    this.pdfTopicId = '';
    this.pdfConfirmed = false;
    this.clearPdfFile('exam');
    this.clearPdfFile('answer');
    this.pdfFileError.set('');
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
      const loadedTopics = await this.api.get<Topic[]>('/topics' + this.contests.query());
      if (request !== this.topicsRequest || contestId !== this.contests.id()) return;
      this.topics.set(loadedTopics);
      await Promise.all([this.loadSummary(), this.load(1)]);
    } catch (e) {
      if (request === this.topicsRequest && contestId === this.contests.id()) this.error.set(message(e));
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
    const request = ++this.topicsRequest;
    const contestId = this.contests.id();
    try {
      const result = await this.api.get<Topic[]>('/topics' + this.contests.query());
      if (request === this.topicsRequest && contestId === this.contests.id()) this.topics.set(result);
    } catch {
      // Keep existing topics list on background refresh failure
    }
  }

  async openEditor(id: string, reactivate = false): Promise<void> {
    if (this.savingEdit() || this.deletingEdit()) return;
    const request = ++this.detailRequest;
    const contestId = this.contests.id();
    this.loadingDetailId.set(id);
    this.editError.set('');
    this.confirmDelete.set(false);
    this.error.set('');
    this.success.set('');
    try {
      const detail = await this.api.get<QuestionDetail>('/questions/' + id);
      if (request !== this.detailRequest || contestId !== this.contests.id()) return;
      this.editStatement = detail.statement;
      this.editAlternatives = detail.alternatives.map((a) => a.text);
      this.editCorrectIndex = detail.correctIndex;
      this.editTopicIds = [...detail.topicIds];
      this.editBoard = detail.board;
      this.editExam = detail.exam;
      this.editRole = detail.role;
      this.editYear = detail.year;
      this.editSourceUrl = detail.sourceUrl ?? '';
      this.editSourceReference = detail.sourceReference ?? '';
      this.editRationale = detail.rationale ?? '';
      this.editAvailable = reactivate ? true : detail.available;
      this.editOfficialConfirmed = false;
      this.editing.set(detail);
    } catch (e) {
      if (request === this.detailRequest && contestId === this.contests.id()) this.error.set(message(e));
    } finally {
      if (request === this.detailRequest) this.loadingDetailId.set(null);
    }
  }

  closeEditor(): void {
    ++this.detailRequest;
    this.editing.set(null);
    this.loadingDetailId.set(null);
    this.confirmDelete.set(false);
    this.editError.set('');
  }

  toggleEditTopic(id: string): void {
    this.editTopicIds = this.editTopicIds.includes(id)
      ? this.editTopicIds.filter((x) => x !== id)
      : [...this.editTopicIds, id];
  }

  addEditOption(): void {
    if (this.editAlternatives.length < 6) this.editAlternatives.push('');
  }

  removeEditOption(): void {
    if (this.editAlternatives.length > 2) {
      this.editAlternatives.pop();
      if (this.editCorrectIndex >= this.editAlternatives.length) this.editCorrectIndex = 0;
    }
  }

  needsOfficialConfirmation(): boolean {
    const detail = this.editing();
    if (!detail || detail.origin !== 'PreviousExam') return false;
    if (!detail.available && this.editAvailable) return true;
    if (this.editStatement !== detail.statement) return true;
    if (this.editCorrectIndex !== detail.correctIndex) return true;
    if (this.editAlternatives.length !== detail.alternatives.length) return true;
    return this.editAlternatives.some((text, idx) => text !== detail.alternatives[idx]?.text);
  }

  async saveEdit(form: NgForm): Promise<void> {
    const detail = this.editing();
    if (!detail || form.invalid || this.savingEdit() || this.deletingEdit()) return;
    if (!this.editTopicIds.length) {
      this.editError.set('Selecione ao menos um tema do concurso.');
      return;
    }
    if (this.needsOfficialConfirmation() && !this.editOfficialConfirmed) {
      this.editError.set('Confirme o enunciado e o gabarito na fonte oficial antes de salvar alterações ou reativar.');
      return;
    }
    const contestId = this.contests.id();
    const request = this.detailRequest;
    this.savingEdit.set(true);
    this.editError.set('');
    this.error.set('');
    this.success.set('');
    try {
      const payload: UpdateQuestionPayload = {
        statement: this.editStatement,
        alternatives: this.editAlternatives,
        correctIndex: this.editCorrectIndex,
        topicIds: this.editTopicIds,
        board: this.editBoard,
        exam: this.editExam,
        role: this.editRole,
        year: this.editYear,
        sourceUrl: detail.origin === 'PreviousExam' ? this.editSourceUrl.trim() || null : null,
        sourceReference: detail.origin === 'PreviousExam' ? this.editSourceReference : null,
        rationale: this.editRationale.trim() || null,
        available: this.editAvailable,
        officialAnswerConfirmed: this.editOfficialConfirmed,
      };
      const updated = await this.api.put<QuestionDetail>('/questions/' + detail.id, payload);
      if (contestId !== this.contests.id() || request !== this.detailRequest) return;
      const wasInReview = !detail.available && updated.available;
      this.closeEditor();
      await Promise.all([this.loadSummary(), this.load(this.questions()?.page ?? 1), this.refreshTopics()]);
      if (contestId !== this.contests.id()) return;
      this.success.set(
        wasInReview
          ? `Questão atualizada e reativada (v${updated.version}).`
          : `Questão atualizada com sucesso (v${updated.version}).`,
      );
    } catch (e) {
      if (contestId === this.contests.id() && request === this.detailRequest) this.editError.set(message(e));
    } finally {
      this.savingEdit.set(false);
    }
  }

  requestDelete(): void {
    this.confirmDelete.set(true);
    this.editError.set('');
  }

  cancelDelete(): void {
    this.confirmDelete.set(false);
  }

  async confirmDeleteQuestion(): Promise<void> {
    const detail = this.editing();
    if (!detail || this.deletingEdit() || this.savingEdit()) return;
    const contestId = this.contests.id();
    const request = this.detailRequest;
    this.deletingEdit.set(true);
    this.editError.set('');
    this.error.set('');
    this.success.set('');
    try {
      const currentPage = this.questions()?.page ?? 1;
      const itemsOnPage = this.questions()?.items.length ?? 0;
      const nextPage = currentPage > 1 && itemsOnPage <= 1 ? currentPage - 1 : currentPage;
      await this.api.delete('/questions/' + detail.id);
      if (contestId !== this.contests.id() || request !== this.detailRequest) return;
      this.closeEditor();
      await Promise.all([this.loadSummary(), this.load(nextPage), this.refreshTopics()]);
      if (contestId !== this.contests.id()) return;
      this.success.set('Questão excluída definitivamente. O histórico de sessões anteriores foi preservado.');
    } catch (e) {
      if (contestId === this.contests.id() && request === this.detailRequest) this.editError.set(message(e));
    } finally {
      this.deletingEdit.set(false);
    }
  }

  async toggleAvailability(q: Question): Promise<void> {
    if (this.togglingId() || this.savingEdit() || this.deletingEdit()) return;
    if (!q.available && q.origin === 'PreviousExam') {
      await this.openEditor(q.id, true);
      return;
    }
    const contestId = this.contests.id();
    this.togglingId.set(q.id);
    this.error.set('');
    this.success.set('');
    try {
      await this.api.post<Question>('/questions/' + q.id + '/availability', { available: !q.available });
      if (contestId !== this.contests.id()) return;
      await Promise.all([this.loadSummary(), this.load(this.questions()?.page ?? 1), this.refreshTopics()]);
      if (contestId !== this.contests.id()) return;
      this.success.set(
        q.available
          ? 'Questão marcada como Em revisão e retirada das novas sessões.'
          : 'Questão reativada e disponível para estudo.',
      );
    } catch (e) {
      if (contestId === this.contests.id()) this.error.set(message(e));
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

  onPdfFileSelected(kind: 'exam' | 'answer', event: Event): void {
    const input = event.target as HTMLInputElement | null;
    const file = input?.files?.[0] ?? null;
    this.pdfFileError.set('');
    if (!file) {
      if (kind === 'exam') this.pdfExamFile = null;
      else this.pdfAnswerFile = null;
      return;
    }
    if (!file.name.toLowerCase().endsWith('.pdf')) {
      this.pdfFileError.set('Selecione apenas arquivos com extensão .pdf.');
      if (kind === 'exam') this.pdfExamFile = null;
      else this.pdfAnswerFile = null;
      if (input) input.value = '';
      return;
    }
    if (file.size < 5 || file.size > this.maxPdfBytes) {
      this.pdfFileError.set('Cada arquivo PDF deve ter até 15 MB.');
      if (kind === 'exam') this.pdfExamFile = null;
      else this.pdfAnswerFile = null;
      if (input) input.value = '';
      return;
    }
    if (kind === 'exam') this.pdfExamFile = file;
    else this.pdfAnswerFile = file;
  }

  clearPdfFile(kind: 'exam' | 'answer'): void {
    if (kind === 'exam') {
      this.pdfExamFile = null;
      const el = this.pdfExamInput()?.nativeElement;
      if (el) el.value = '';
    } else {
      this.pdfAnswerFile = null;
      const el = this.pdfAnswerInput()?.nativeElement;
      if (el) el.value = '';
    }
  }

  formatFileSize(bytes: number): string {
    if (bytes < 1024 * 1024) return `${Math.max(1, Math.round(bytes / 1024))} KB`;
    return `${(bytes / (1024 * 1024)).toFixed(1)} MB`;
  }

  async submitPdfImport(form: NgForm): Promise<void> {
    const contestId = this.contests.id();
    if (
      form.invalid ||
      this.busy() ||
      !contestId ||
      !this.ai() ||
      !this.pdfExamFile ||
      !this.pdfConfirmed ||
      (!this.pdfAutoClassify && !this.pdfTopicId) ||
      (this.pdfAutoClassify && !this.topics().length)
    ) {
      return;
    }
    this.busy.set(true);
    this.error.set('');
    this.success.set('');
    this.pdfFileError.set('');
    try {
      const fd = new FormData();
      fd.append('examFile', this.pdfExamFile);
      if (this.pdfAnswerFile) fd.append('answerKeyFile', this.pdfAnswerFile);
      fd.append('contestId', contestId);
      if (!this.pdfAutoClassify && this.pdfTopicId) fd.append('topicId', this.pdfTopicId);
      fd.append('board', this.pdfBoard.trim());
      fd.append('exam', this.pdfExam.trim());
      if (this.pdfRole.trim()) fd.append('role', this.pdfRole.trim());
      if (this.pdfYear !== null && this.pdfYear !== undefined) fd.append('year', String(this.pdfYear));
      if (this.pdfSourceUrl.trim()) fd.append('sourceUrl', this.pdfSourceUrl.trim());
      fd.append('officialAnswerConfirmed', String(this.pdfConfirmed));

      await this.api.post('/questions/import-pdf', fd);
      if (contestId !== this.contests.id()) return;
      this.clearPdfFile('exam');
      this.clearPdfFile('answer');
      this.pdfExam = '';
      this.pdfYear = null;
      this.pdfSourceUrl = '';
      this.pdfConfirmed = false;
      this.success.set(
        'Importação de prova iniciada. Acompanhe o processamento abaixo; as questões confirmadas aparecerão automaticamente no banco.',
      );
      void this.jobsPanel()?.load();
    } catch (e) {
      if (contestId === this.contests.id()) this.error.set(message(e));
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
