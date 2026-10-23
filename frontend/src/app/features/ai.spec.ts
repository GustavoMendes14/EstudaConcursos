import { TestBed } from '@angular/core/testing';
import { signal } from '@angular/core';
import { describe, it, expect, vi, beforeEach } from 'vitest';
import { Api, Auth } from '../core/api';
import { ChatGptState } from '../core/chatgpt';
import { ChatGptStatus } from '../core/models';
import { AiPage } from './ai';

const connected = (): ChatGptStatus => ({
  source: 'ChatGpt', ready: true, apiKeyConfigured: true, activeProfileId: 'profile-fixture', lastError: null,
  profiles: [{ id: 'profile-fixture', label: 'Conexão fixture', email: 'fixture@example.invalid', connected: true,
    planEnabled: true, model: 'gpt-6.1-sol', models: [{ id: 'gpt-6.1-sol', name: 'GPT-6.1 Sol' }] }],
});

describe('Conexão do plano ChatGPT', () => {
  beforeEach(() => localStorage.clear());
  async function create(status: ChatGptStatus) {
    const api = { post: vi.fn(), get: vi.fn() };
    const state = { status: signal<ChatGptStatus | null>(status), load: vi.fn().mockResolvedValue(undefined) };
    await TestBed.configureTestingModule({ imports: [AiPage], providers: [
      { provide: Api, useValue: api }, { provide: ChatGptState, useValue: state },
      { provide: Auth, useValue: { user: signal({ id: 'fixture-user' }) } },
    ] }).compileComponents();
    const fixture = TestBed.createComponent(AiPage);
    fixture.detectChanges(); await fixture.whenStable(); fixture.detectChanges();
    return { fixture, api, state };
  }
  it('confirma o plano na primeira conexão e oferece controle de uso, modelo e desconexão', async () => {
    const { fixture, api, state } = await create(connected());
    const root: HTMLElement = fixture.nativeElement;
    expect(root.textContent).toContain('Usando plano ChatGPT');
    expect(root.querySelector('[role="dialog"]')).not.toBeNull();
    (root.querySelector('#chatgpt-welcome-dismiss') as HTMLButtonElement).click();
    fixture.detectChanges();
    expect(root.querySelector('[role="dialog"]')).toBeNull();
    expect(root.textContent).toContain('fixture@example.invalid');
    expect(root.querySelector<HTMLSelectElement>('select')!.value).toBe('gpt-6.1-sol');
    expect(root.querySelector<HTMLAnchorElement>('a[href*="settings/Usage"]')).not.toBeNull();
    const profile = connected().profiles[0];
    api.post.mockResolvedValueOnce(connected());
    await fixture.componentInstance.choose('ChatGpt', profile);
    expect(api.post).toHaveBeenCalledWith('/chatgpt/preferences', { source: 'ChatGpt', profileId: profile.id, model: 'gpt-6.1-sol' });
    expect(fixture.componentInstance.welcome()).toBe(false);
    api.post.mockResolvedValueOnce({ remoteRevoked: false, message: 'Revogação remota não confirmada.' });
    state.load.mockImplementation(async () => state.status.set({ ...connected(), ready: false, profiles: [] }));
    await fixture.componentInstance.disconnect(profile);
    fixture.detectChanges();
    expect(root.textContent).toContain('Revogação remota não confirmada.');
  });
  it('apresenta API key como escolha com cobrança separada, sem selecionar essa opção automaticamente', async () => {
    const status = { ...connected(), ready: false, profiles: [], activeProfileId: null };
    const { fixture, api } = await create(status);
    expect(api.post).not.toHaveBeenCalled();
    expect(fixture.nativeElement.textContent).toContain('cobrança por consumo');
    expect(fixture.nativeElement.textContent).toContain('conexão pendente');
    api.post.mockResolvedValue({ ...status, source: 'ApiKey', ready: true });
    await fixture.componentInstance.choose('ApiKey');
    expect(api.post).toHaveBeenCalledWith('/chatgpt/preferences', { source: 'ApiKey', profileId: null, model: null });
  });
});
