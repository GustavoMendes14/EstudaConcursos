import { Injectable, inject, signal } from '@angular/core';
import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { firstValueFrom, Observable } from 'rxjs';
import { User } from './models';
export class ApiError extends Error {
  constructor(
    message: string,
    public status: number,
  ) {
    super(message);
  }
}
@Injectable({ providedIn: 'root' })
export class Api {
  private http = inject(HttpClient);
  get<T>(url: string): Promise<T> {
    return this.send(this.http.get<T>('/api' + url));
  }
  post<T>(url: string, body: unknown = {}): Promise<T> {
    return this.send(this.http.post<T>('/api' + url, body));
  }
  put<T>(url: string, body: unknown): Promise<T> {
    return this.send(this.http.put<T>('/api' + url, body));
  }
  delete<T = void>(url: string): Promise<T> {
    return this.send(this.http.delete<T>('/api' + url));
  }
  private async send<T>(request: Observable<T>): Promise<T> {
    try {
      return await firstValueFrom(request);
    } catch (error) {
      if (error instanceof HttpErrorResponse)
        throw new ApiError(
          error.error?.title ??
            (error.status === 0
              ? 'Não foi possível acessar o servidor. Verifique se a API está em execução.'
              : error.status === 429
                ? 'Muitas solicitações. Aguarde um momento.'
                : 'Não foi possível concluir a solicitação.'),
          error.status,
        );
      throw error;
    }
  }
}
@Injectable({ providedIn: 'root' })
export class Auth {
  private api = inject(Api);
  user = signal<User | null>(null);
  connectionError = signal('');
  async initialize(): Promise<void> {
    try {
      await this.api.get<void>('/auth/csrf');
      this.user.set(await this.api.get<User>('/auth/me'));
    } catch (e) {
      if (!(e instanceof ApiError && e.status === 401)) this.connectionError.set(message(e));
    }
  }
  async login(email: string, password: string): Promise<void> {
    await this.api.get<void>('/auth/csrf');
    this.user.set(await this.api.post<User>('/auth/login', { email, password }));
    await this.api.get<void>('/auth/csrf');
    this.connectionError.set('');
  }
  async register(displayName: string, email: string, password: string): Promise<void> {
    await this.api.get<void>('/auth/csrf');
    this.user.set(await this.api.post<User>('/auth/register', { displayName, email, password }));
    await this.api.get<void>('/auth/csrf');
    this.connectionError.set('');
  }
  async logout(): Promise<void> {
    await this.api.post<void>('/auth/logout');
    this.user.set(null);
    await this.api.get<void>('/auth/csrf');
  }
}
export function message(error: unknown): string {
  return error instanceof Error ? error.message : 'Não foi possível concluir a solicitação.';
}
