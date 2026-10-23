import { Component, computed, inject, OnDestroy, signal } from '@angular/core';
import { DatePipe } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { Api, message } from '../core/api';
import { Contests } from '../core/contests';
import { Capabilities, Job, Topic, TopicGuide } from '../core/models';
import { ContestPicker } from '../shared/contest-picker';
import { JobsPanel } from '../shared/jobs';

@Component({ selector: 'app-guides', imports: [FormsModule, DatePipe, ContestPicker, JobsPanel],
  templateUrl: './guides.html', styleUrl: './guides.css' })
export class GuidesPage implements OnDestroy {
  private api = inject(Api);
  contests = inject(Contests);
  topics = signal<Topic[]>([]);
  guides = signal<TopicGuide[]>([]);
  jobs = signal<Job[]>([]);
  selectedId = signal('');
  query = signal('');
  busy = signal(false);
  busyAction = signal<'single' | 'all' | ''>('');
  loading = signal(true);
  ai = signal(false);
  error = signal('');
  notice = signal('');
  visibleTopics = computed(() => this.topics().filter(t => t.name.toLocaleLowerCase('pt-BR').includes(this.query().trim().toLocaleLowerCase('pt-BR'))));
  topic = computed(() => this.topics().find(t => t.id === this.selectedId()));
  guide = computed(() => this.guides().find(g => g.topicId === this.selectedId()));
  batchPending = computed(() => this.jobs().some(j => j.kind === 'GenerateTopicGuides' &&
    j.contestId === this.contests.id() && ['Queued', 'Processing'].includes(j.status)));
  pending = computed(() => this.batchPending() || this.jobs().some(j => j.kind === 'GenerateTopicGuide' &&
    j.contestId === (this.contests.id() || null) && j.label === this.topic()?.name && ['Queued', 'Processing'].includes(j.status)));
  private polling = false;
  private revision = 0;
  private timer = setInterval(() => { void this.refresh(); }, 5000);
  constructor() { void this.initialize(); }
  async initialize(): Promise<void> {
    try { await this.contests.load(); this.ai.set((await this.api.get<Capabilities>('/capabilities')).ai); await this.changeContest(); }
    catch (e) { this.error.set(message(e)); }
    finally { this.loading.set(false); }
  }
  async changeContest(): Promise<void> {
    const revision = ++this.revision;
    this.selectedId.set(''); this.guides.set([]); this.jobs.set([]); this.topics.set([]); this.query.set('');
    this.error.set(''); this.notice.set(''); this.loading.set(true);
    try {
      const topics = await this.api.get<Topic[]>('/topics' + this.contests.query());
      if (revision !== this.revision) return;
      this.topics.set(topics); this.selectedId.set(topics[0]?.id ?? '');
      await this.refresh(true);
    } catch (e) { if (revision === this.revision) this.error.set(message(e)); }
    finally { if (revision === this.revision) this.loading.set(false); }
  }
  async refresh(force = false): Promise<void> {
    if (this.polling && !force) return;
    const revision = this.revision;
    this.polling = true;
    try {
      const jobs = await this.api.get<Job[]>('/jobs');
      if (revision !== this.revision) return;
      const changes = JSON.stringify(jobs.filter(j => ['GenerateTopicGuide', 'GenerateTopicGuides'].includes(j.kind))) !==
        JSON.stringify(this.jobs().filter(j => ['GenerateTopicGuide', 'GenerateTopicGuides'].includes(j.kind)));
      this.jobs.set(jobs);
      if (force || changes) {
        const guides = await this.api.get<TopicGuide[]>('/topic-guides' + this.contests.query());
        if (revision === this.revision) this.guides.set(guides);
      }
    } catch (e) { if (revision === this.revision) this.error.set(message(e)); }
    finally { this.polling = false; }
  }
  async generate(all = false): Promise<void> {
    const topic = this.topic(), revision = this.revision;
    if (this.busy() || !this.ai() || (all ? !this.contests.id() || !this.topics().length || this.batchPending() : !topic || this.pending())) return;
    this.busy.set(true); this.busyAction.set(all ? 'all' : 'single'); this.error.set(''); this.notice.set('');
    try {
      await this.api.post(all ? '/topic-guides/batch' : '/topic-guides', all ? { contestId: this.contests.id() } : { topicId: topic!.id });
      if (revision !== this.revision) return;
      this.notice.set(all ? 'Preparação de todos os temas solicitada. Acompanhe cada tema no lote abaixo; materiais anteriores continuam disponíveis.' :
        'Material solicitado para “' + topic!.name + '”. Você pode continuar estudando enquanto a IA prepara o conteúdo.');
      await this.refresh(true);
    } catch (e) { if (revision === this.revision) this.error.set(message(e)); }
    finally { this.busy.set(false); this.busyAction.set(''); }
  }
  hasGuide(id: string): boolean { return this.guides().some(g => g.topicId === id); }
  jumpTo(event: Event, id: string, index: number): void {
    event.preventDefault();
    const section = document.getElementById('guide-section-' + id + '-' + index);
    section?.scrollIntoView({ block: 'start' });
    if (section) { section.tabIndex = -1; section.focus({ preventScroll: true }); }
  }
  ngOnDestroy(): void { ++this.revision; clearInterval(this.timer); }
}
