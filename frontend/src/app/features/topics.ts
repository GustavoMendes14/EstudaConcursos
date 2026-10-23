import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule, NgForm } from '@angular/forms';
import { Api, message } from '../core/api';
import { Topic } from '../core/models';
import { Contests } from '../core/contests';
import { ContestPicker } from '../shared/contest-picker';
@Component({ selector: 'app-topics', imports: [FormsModule, ContestPicker], templateUrl: './topics.html' })
export class TopicsPage {
  private api = inject(Api);
  contests = inject(Contests);
  topics = signal<Topic[]>([]);
  error = signal('');
  success = signal('');
  busy = signal(false);
  loading = signal(true);
  search = signal('');
  name = '';
  parentId: string | null = null;
  editingId: string | null = null;
  visible = computed(() => {
    const all = this.topics(),
      text = this.search().toLocaleLowerCase('pt-BR'),
      rows: { topic: Topic; depth: number }[] = [];
    const visit = (parent: string | null, depth: number): void => {
      for (const t of all.filter((x) => x.parentId === parent)) {
        if (!text || t.name.toLocaleLowerCase('pt-BR').includes(text))
          rows.push({ topic: t, depth });
        visit(t.id, depth + 1);
      }
    };
    visit(null, 0);
    return rows;
  });
  constructor() {
    void this.initialize();
  }
  async initialize(): Promise<void> { try { await this.contests.load(); await this.load(); } catch(e) { this.error.set(message(e)); } }
  async changeContest(): Promise<void> { this.cancel(); await this.load(); }
  async load(): Promise<void> {
    try {
      this.topics.set(await this.api.get<Topic[]>('/topics' + this.contests.query()));
    } catch (e) {
      this.error.set(message(e));
    } finally {
      this.loading.set(false);
    }
  }
  edit(topic: Topic): void {
    this.editingId = topic.id;
    this.name = topic.name;
    this.parentId = topic.parentId;
    this.error.set('');
    this.success.set('');
  }
  cancel(): void {
    this.editingId = null;
    this.name = '';
    this.parentId = null;
  }
  async save(form: NgForm): Promise<void> {
    if (form.invalid || this.busy()) return;
    this.busy.set(true);
    this.error.set('');
    this.success.set('');
    try {
      const body = { name: this.name, parentId: this.parentId, contestId: this.contests.id() || null };
      if (this.editingId) await this.api.put('/topics/' + this.editingId, body);
      else await this.api.post('/topics', body);
      this.cancel();
      form.resetForm({ parentId: null });
      this.success.set('Tema salvo. Você já pode usá-lo nas suas sessões.');
      await this.load();
    } catch (e) {
      this.error.set(message(e));
    } finally {
      this.busy.set(false);
    }
  }
}
