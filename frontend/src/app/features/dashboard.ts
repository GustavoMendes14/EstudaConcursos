import { Component, inject, signal } from '@angular/core';
import { DatePipe } from '@angular/common';
import { RouterLink } from '@angular/router';
import { Api, Auth, message } from '../core/api';
import { Dashboard } from '../core/models';
import { Contests } from '../core/contests';
import { ContestPicker } from '../shared/contest-picker';

@Component({
  selector: 'app-dashboard',
  imports: [RouterLink, DatePipe, ContestPicker],
  templateUrl: './dashboard.html',
  styleUrl: './dashboard.css',
})
export class DashboardPage {
  private api = inject(Api);
  contests = inject(Contests);
  auth = inject(Auth);
  private loadRequest = 0;

  data = signal<Dashboard | null>(null);
  error = signal('');
  loading = signal(false);
  today = new Date();

  constructor() {
    void this.initialize();
  }

  async initialize(): Promise<void> {
    try {
      await this.contests.load();
      await this.load();
    } catch (e) {
      this.error.set(message(e));
    }
  }

  async changeContest(): Promise<void> {
    this.data.set(null);
    await this.load();
  }

  async load(): Promise<void> {
    const request = ++this.loadRequest;
    const contestId = this.contests.id();
    this.loading.set(true);
    this.error.set('');
    try {
      const result = await this.api.get<Dashboard>('/dashboard' + this.contests.query());
      if (request !== this.loadRequest || contestId !== this.contests.id()) return;
      this.data.set(result);
    } catch (e) {
      if (request === this.loadRequest && contestId === this.contests.id()) {
        this.error.set(message(e));
      }
    } finally {
      if (request === this.loadRequest) this.loading.set(false);
    }
  }
}
