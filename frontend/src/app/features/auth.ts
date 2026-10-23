import { Component, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router } from '@angular/router';
import { Auth, message } from '../core/api';
@Component({ selector: 'app-auth', imports: [FormsModule], templateUrl: './auth.html' })
export class AuthPage {
  auth = inject(Auth);
  private router = inject(Router);
  register = signal(false);
  busy = signal(false);
  error = signal('');
  name = '';
  email = '';
  password = '';
  constructor() {
    if (this.auth.user()) void this.router.navigateByUrl('/');
  }
  toggle(): void {
    this.register.update((x) => !x);
    this.error.set('');
  }
  async submit(): Promise<void> {
    if (this.busy()) return;
    this.busy.set(true);
    this.error.set('');
    try {
      if (this.register()) await this.auth.register(this.name, this.email, this.password);
      else await this.auth.login(this.email, this.password);
      await this.router.navigateByUrl('/');
    } catch (e) {
      this.error.set(message(e));
    } finally {
      this.busy.set(false);
    }
  }
}
