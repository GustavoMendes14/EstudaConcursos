import { Component, computed, inject, signal } from '@angular/core';
import { DatePipe } from '@angular/common';
import { RouterLink } from '@angular/router';
import { Api, message } from '../core/api';
import { Origin, Page, PerformancePeriod, PerformanceReport, SessionSummary } from '../core/models';
import { Contests } from '../core/contests';
import { ContestPicker } from '../shared/contest-picker';

@Component({
  selector: 'app-history',
  imports: [DatePipe, RouterLink, ContestPicker],
  templateUrl: './history.html',
  styleUrl: './history.css',
})
export class HistoryPage {
  private api = inject(Api);
  contests = inject(Contests);
  private performanceRequest = 0;
  private historyRequest = 0;

  readonly periods: { value: PerformancePeriod; label: string }[] = [
    { value: '7d', label: '7 dias' },
    { value: '30d', label: '30 dias' },
    { value: '90d', label: '90 dias' },
    { value: 'all', label: 'Todo período' },
  ];
  readonly origins: { value: Origin | 'all'; label: string }[] = [
    { value: 'all', label: 'Todas' },
    { value: 'PreviousExam', label: 'Concurso anterior' },
    { value: 'AiGenerated', label: 'Gerada por IA' },
  ];

  period = signal<PerformancePeriod>('30d');
  origin = signal<Origin | 'all'>('all');
  performance = signal<PerformanceReport | null>(null);
  performanceLoading = signal(false);
  performanceError = signal('');

  data = signal<Page<SessionSummary> | null>(null);
  error = signal('');
  loadingPage = signal<number | null>(null);

  maxTimelineAnswered = computed(() =>
    Math.max(1, ...(this.performance()?.timeline.map((p) => p.answered) ?? [1])),
  );

  constructor() {
    void this.initialize();
  }

  async initialize(): Promise<void> {
    try {
      await this.contests.load();
      await this.changeContest();
    } catch (e) {
      const msg = message(e);
      this.error.set(msg);
      this.performanceError.set(msg);
    }
  }

  async changeContest(): Promise<void> {
    this.performance.set(null);
    this.performanceError.set('');
    this.data.set(null);
    this.error.set('');
    await Promise.all([this.loadPerformance(), this.load(1)]);
  }

  async setPeriod(value: PerformancePeriod): Promise<void> {
    this.period.set(value);
    await this.loadPerformance();
  }

  async setOrigin(value: Origin | 'all'): Promise<void> {
    this.origin.set(value);
    await this.loadPerformance();
  }

  async loadPerformance(): Promise<void> {
    const request = ++this.performanceRequest;
    const contestId = this.contests.id();
    this.performanceLoading.set(true);
    this.performanceError.set('');
    try {
      const params = new URLSearchParams();
      if (contestId) params.set('contestId', contestId);
      params.set('period', this.period());
      if (this.origin() !== 'all') params.set('origin', this.origin());
      params.set('tzOffsetMinutes', String(-new Date().getTimezoneOffset()));
      const report = await this.api.get<PerformanceReport>('/reporting/performance?' + params.toString());
      if (request !== this.performanceRequest || contestId !== this.contests.id()) return;
      this.performance.set(report);
    } catch (e) {
      if (request === this.performanceRequest && contestId === this.contests.id()) {
        this.performanceError.set(message(e));
      }
    } finally {
      if (request === this.performanceRequest) this.performanceLoading.set(false);
    }
  }

  async load(page = 1): Promise<void> {
    const request = ++this.historyRequest;
    const contestId = this.contests.id();
    this.loadingPage.set(page);
    this.error.set('');
    try {
      const result = await this.api.get<Page<SessionSummary>>('/history?page=' + page + this.contests.query('&'));
      if (request !== this.historyRequest || contestId !== this.contests.id()) return;
      this.data.set(result);
    } catch (e) {
      if (request === this.historyRequest && contestId === this.contests.id()) {
        this.error.set(message(e));
      }
    } finally {
      if (request === this.historyRequest) this.loadingPage.set(null);
    }
  }

  formatDay(isoDate: string): string {
    const parts = isoDate.split('-');
    return parts.length === 3 ? `${parts[2]}/${parts[1]}` : isoDate;
  }

  originLabel(origin: Origin): string {
    return origin === 'PreviousExam' ? 'Concurso anterior' : 'Gerada por IA';
  }
}
