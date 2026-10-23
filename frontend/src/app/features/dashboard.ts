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
})
export class DashboardPage {
  private api = inject(Api);
  contests = inject(Contests);
  auth = inject(Auth);
  data = signal<Dashboard | null>(null);
  error = signal('');
  loading = signal(false);
  today = new Date();
  constructor() {
    void this.initialize();
  }
  async initialize(): Promise<void> { try { await this.contests.load(); await this.load(); } catch(e) { this.error.set(message(e)); } }
  async load(): Promise<void> {
    this.loading.set(true);
    this.error.set('');
    try {
      this.data.set(await this.api.get<Dashboard>('/dashboard' + this.contests.query()));
    } catch (e) {
      this.error.set(message(e));
    } finally { this.loading.set(false); }
  }
}
