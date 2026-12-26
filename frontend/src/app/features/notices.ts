import { Component, inject, signal } from '@angular/core';
import { DatePipe } from '@angular/common';
import { RouterLink } from '@angular/router';
import { FormsModule, NgForm } from '@angular/forms';
import { Api, message } from '../core/api';
import { Capabilities, ExamSource, Notice, Topic } from '../core/models';
import { Contests } from '../core/contests';
import { JobsPanel } from '../shared/jobs';
@Component({
  selector: 'app-notices',
  imports: [FormsModule, DatePipe, JobsPanel, RouterLink],
  templateUrl: './notices.html',
})
export class NoticesPage {
  private api = inject(Api);
  contests = inject(Contests);
  sourceDomains = '';
  researchAfterAnalysis = true;
  settings: Record<string, { board: string; sourceDomains: string; researchAfterAnalysis: boolean }> = {};
  sources = signal<Record<string, ExamSource[]>>({});
  notices = signal<Notice[]>([]);
  topics = signal<Topic[]>([]);
  error = signal('');
  success = signal('');
  busy = signal(false);
  busyAction = signal('');
  updating = signal(false);
  loadingSources = signal<string[]>([]);
  ai = signal(false);
  file: File | null = null;
  title = '';
  role = '';
  constructor() {
    void this.load();
  }
  async load(manual = false): Promise<void> {
    if (manual && this.updating()) return;
    if (manual) this.updating.set(true);
    try {
      const [notices, topics, cap] = await Promise.all([
        this.contests.load().then(() => this.contests.items()),
        this.api.get<Topic[]>('/topics'),
        this.api.get<Capabilities>('/capabilities'),
      ]);
      this.notices.set(notices);
      for (const notice of notices) this.settings[notice.id] = { board: notice.board,
        sourceDomains: notice.sourceDomains ?? '', researchAfterAnalysis: notice.researchAfterAnalysis ?? true };
      this.topics.set(topics);
      this.ai.set(cap.ai);
    } catch (e) {
      this.error.set(message(e));
    } finally { if (manual) this.updating.set(false); }
  }
  choose(event: Event): void {
    const input = event.target as HTMLInputElement;
    this.file = input.files?.[0] ?? null;
    this.error.set('');
    if (
      this.file &&
      (this.file.size > 15 * 1024 * 1024 || !this.file.name.toLowerCase().endsWith('.pdf'))
    ) {
      this.error.set('Selecione um PDF de até 15 MB.');
      this.file = null;
      input.value = '';
    }
  }
  topicName(id: string): string {
    return this.topics().find((t) => t.id === id)?.name ?? 'Tema';
  }
  useContest(notice: Notice): void { this.contests.choose(notice.id); }
  async saveSettings(notice: Notice): Promise<void> {
    if (this.busy()) return;
    this.busyAction.set('settings:' + notice.id);
    this.busy.set(true); this.error.set('');
    try { await this.api.put('/notices/' + notice.id + '/settings', this.settings[notice.id]); this.success.set('Configurações do concurso salvas.'); await this.load(); }
    catch(e) { this.error.set(message(e)); } finally { this.busy.set(false); this.busyAction.set(''); }
  }
  async research(notice: Notice): Promise<void> {
    if (this.busy()) return;
    this.busyAction.set('research:' + notice.id);
    this.busy.set(true); this.error.set(''); this.useContest(notice);
    try { await this.api.post('/notices/' + notice.id + '/research'); this.success.set('Busca de questões anteriores agendada por tema. Acompanhe os processamentos.'); }
    catch(e) { this.error.set(message(e)); } finally { this.busy.set(false); this.busyAction.set(''); }
  }
  async loadSources(notice: Notice): Promise<void> {
    if (this.loadingSources().includes(notice.id)) return;
    this.loadingSources.update(ids => [...ids, notice.id]);
    try { const sources = await this.api.get<ExamSource[]>('/notices/' + notice.id + '/sources'); this.sources.update(value => ({ ...value, [notice.id]: sources })); }
    catch(e) { this.error.set(message(e)); }
    finally { this.loadingSources.update(ids => ids.filter(id => id !== notice.id)); }
  }
  async upload(form: NgForm): Promise<void> {
    if (!this.file || form.invalid || this.busy()) return;
    this.busy.set(true);
    this.busyAction.set('upload');
    this.error.set('');
    this.success.set('');
    try {
      const data = new FormData();
      data.append('file', this.file);
      data.append('title', this.title);
      data.append('role', this.role);
      data.append('researchAfterAnalysis', String(this.researchAfterAnalysis));
      data.append('sourceDomains', this.sourceDomains);
      await this.api.post('/notices', data);
      this.success.set(
        'Edital recebido. Acompanhe a análise abaixo e atualize a lista ao concluir.',
      );
      await this.load();
    } catch (e) {
      this.error.set(message(e));
    } finally {
      this.busy.set(false);
      this.busyAction.set('');
    }
  }
}
