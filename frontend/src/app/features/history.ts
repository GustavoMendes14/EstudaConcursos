import { Component, inject, signal } from '@angular/core';
import { DatePipe } from '@angular/common';
import { RouterLink } from '@angular/router';
import { Api, message } from '../core/api';
import { Page, SessionSummary } from '../core/models';
import { Contests } from '../core/contests';
import { ContestPicker } from '../shared/contest-picker';
@Component({
  selector: 'app-history',
  imports: [DatePipe, RouterLink, ContestPicker],
  templateUrl: './history.html',
})
export class HistoryPage {
  private api = inject(Api);
  contests = inject(Contests);
  data = signal<Page<SessionSummary> | null>(null);
  error = signal('');
  loadingPage = signal<number | null>(null);
  constructor() {
    void this.initialize();
  }
  async initialize(): Promise<void> { try { await this.contests.load(); await this.load(); } catch(e) { this.error.set(message(e)); } }
  async load(page = 1): Promise<void> {
    this.loadingPage.set(page);
    this.error.set('');
    try {
      this.data.set(await this.api.get<Page<SessionSummary>>('/history?page=' + page + this.contests.query('&')));
    } catch (e) {
      this.error.set(message(e));
    } finally { this.loadingPage.set(null); }
  }
}
