import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { Api, message } from '../core/api';
import { Capabilities, Origin, StudyItem, StudySession, Topic } from '../core/models';
import { Contests } from '../core/contests';
import { OriginBadge } from '../shared/origin-badge';
import { ContestPicker } from '../shared/contest-picker';
@Component({
  selector: 'app-study',
  imports: [OriginBadge, FormsModule, RouterLink, ContestPicker],
  templateUrl: './study.html',
})
export class StudyPage {
  private api = inject(Api);
  contests = inject(Contests);
  private route = inject(ActivatedRoute);
  private router = inject(Router);
  topics = signal<Topic[]>([]);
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
  origin: Origin | 'all' = 'all';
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
      const [topics, capabilities] = await Promise.all([
        this.api.get<Topic[]>('/topics' + this.contests.query()),
        this.api.get<Capabilities>('/capabilities'),
      ]);
      this.topics.set(topics);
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
    this.selectedTopics = [];
    try { this.topics.set(await this.api.get<Topic[]>('/topics' + this.contests.query())); }
    catch (e) { this.error.set(message(e)); }
  }
  async start(): Promise<void> {
    if (this.busy()) return;
    this.busy.set(true);
    this.busyAction.set('start');
    this.error.set('');
    try {
      const session = await this.api.post<StudySession>('/study/sessions', {
        topicIds: this.selectedTopics,
        origin: this.origin === 'all' ? null : this.origin,
        count: this.count,
        contestId: this.contests.id() || null,
      });
      this.session.set(session);
      await this.router.navigate(['/estudar', session.id]);
    } catch (e) {
      this.error.set(message(e));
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
