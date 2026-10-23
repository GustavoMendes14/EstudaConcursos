import { TestBed } from '@angular/core/testing';
import { signal } from '@angular/core';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { Api } from '../core/api';
import { Contests } from '../core/contests';
import { TopicGuide } from '../core/models';
import { GuidesPage } from './guides';

const material: TopicGuide = { id: 'guide', topicId: 'topic', topicName: 'Português', createdAt: '2026-10-22T00:00:00Z', model: 'fixture', promptVersion: 'v1',
  content: { overview: 'Introdução salva.', sections: [{ title: 'Conceito', explanation: 'Explicação didática.', example: 'Exemplo prático.' }], keyPoints: ['Revisão'], commonMistakes: ['Erro comum'], resources: [{ title: 'Leitura', url: 'https://example.test', description: 'Descrição' }] } };
describe('Biblioteca de temas', () => {
  const api = { get: vi.fn(), post: vi.fn() };
  const contests = { id: signal('contest'), selected: signal(null), items: signal([]), load: vi.fn(), query: () => '?contestId=' + contests.id() };
  beforeEach(async () => {
    vi.resetAllMocks(); contests.id.set('contest'); contests.load.mockResolvedValue(undefined);
    api.get.mockImplementation((url: string) => Promise.resolve(url.startsWith('/topics') ? [{ id: 'topic', name: 'Português' }, { id: 'other', name: 'Matemática' }] :
      url.startsWith('/topic-guides') ? [material] : url === '/capabilities' ? { ai: true } : []));
    api.post.mockResolvedValue({ id: 'job' });
    await TestBed.configureTestingModule({ imports: [GuidesPage], providers: [{ provide: Api, useValue: api }, { provide: Contests, useValue: contests }] }).compileComponents();
  });
  it('carrega material salvo por concurso, filtra temas e mantém o índice no módulo', async () => {
    const fixture = TestBed.createComponent(GuidesPage), page = fixture.componentInstance;
    await fixture.whenStable(); fixture.detectChanges();
    expect(api.get).toHaveBeenCalledWith('/topic-guides?contestId=contest');
    expect(fixture.nativeElement.textContent).toContain('Introdução salva.');
    expect(fixture.nativeElement.querySelector('.guide-contents a').getAttribute('href')).toBe('/biblioteca#guide-section-guide-0');
    page.query.set('matem'); fixture.detectChanges();
    expect(fixture.nativeElement.querySelectorAll('.guide-index nav button').length).toBe(1);
    fixture.nativeElement.querySelector('.guide-index nav button').click(); fixture.detectChanges();
    expect(page.selectedId()).toBe('other'); expect(page.guide()).toBeUndefined();
    expect(fixture.nativeElement.textContent).toContain('Preparar material com IA'); fixture.destroy();
  });
  it('aguarda a confirmação ao gerar e preserva o material anterior se a atualização falhar', async () => {
    const fixture = TestBed.createComponent(GuidesPage), page = fixture.componentInstance;
    await fixture.whenStable();
    let reject!: (reason: Error) => void;
    api.post.mockReturnValue(new Promise((_, fail) => { reject = fail; }));
    const pending = page.generate(); fixture.detectChanges();
    expect(page.notice()).toBe(''); expect(page.busy()).toBe(true);
    await page.generate(); expect(api.post).toHaveBeenCalledTimes(1);
    expect(api.post).toHaveBeenCalledWith('/topic-guides', { topicId: 'topic' });
    expect(page.guide()?.id).toBe('guide'); reject(new Error('Limite da conta')); await pending; fixture.detectChanges();
    expect(page.error()).toBe('Limite da conta'); expect(page.busy()).toBe(false); expect(page.notice()).toBe('');
    expect(fixture.nativeElement.textContent).toContain('Introdução salva.'); fixture.destroy();
  });
  it('reconhece material em preparação e mantém a leitura disponível sem IA conectada', async () => {
    const fixture = TestBed.createComponent(GuidesPage), page = fixture.componentInstance; await fixture.whenStable();
    page.jobs.set([{ id: 'job', contestId: 'contest', label: 'Português', kind: 'GenerateTopicGuide', status: 'Processing', error: null, attempts: 1, createdAt: '', result: null }]);
    fixture.detectChanges(); expect(page.pending()).toBe(true); await page.generate(); expect(api.post).not.toHaveBeenCalled();
    page.ai.set(false); fixture.detectChanges(); expect(fixture.nativeElement.textContent).toContain('Introdução salva.');
    expect(fixture.nativeElement.querySelector('button.primary').disabled).toBe(true); fixture.destroy();
  });
  it('não baixa novamente todo o material se nenhuma geração mudou', async () => {
    const fixture = TestBed.createComponent(GuidesPage), page = fixture.componentInstance; await fixture.whenStable();
    api.get.mockClear(); await page.refresh();
    expect(api.get).toHaveBeenCalledWith('/jobs');
    expect(api.get).not.toHaveBeenCalledWith('/topic-guides?contestId=contest'); fixture.destroy();
  });
  it('agenda todos os temas em uma chamada e só confirma após o servidor responder', async () => {
    const fixture = TestBed.createComponent(GuidesPage), page = fixture.componentInstance; await fixture.whenStable();
    let done!: (value: unknown) => void;
    api.post.mockReturnValue(new Promise(resolve => { done = resolve; }));
    const pending = page.generate(true); fixture.detectChanges();
    expect(api.post).toHaveBeenCalledWith('/topic-guides/batch', { contestId: 'contest' });
    expect(page.notice()).toBe(''); expect(page.busyAction()).toBe('all');
    expect(fixture.nativeElement.querySelector('button[aria-busy="true"]').textContent).toContain('Solicitando todos os temas');
    await page.generate(true); expect(api.post).toHaveBeenCalledTimes(1);
    done({ id: 'batch' }); await pending;
    expect(page.notice()).toContain('todos os temas'); expect(page.guide()?.id).toBe('guide');
    expect(page.busyAction()).toBe(''); fixture.destroy();
  });
  it('bloqueia nova geração durante um lote e atualiza os materiais quando seu progresso muda', async () => {
    const fixture = TestBed.createComponent(GuidesPage), page = fixture.componentInstance; await fixture.whenStable();
    const batch = { id: 'batch', contestId: 'contest', kind: 'GenerateTopicGuides' as const, status: 'Processing' as const,
      error: null, attempts: 1, createdAt: '', result: { total: 2, processed: 0 } };
    page.jobs.set([batch]); fixture.detectChanges();
    expect(page.batchPending()).toBe(true); expect(page.pending()).toBe(true);
    await page.generate(true); await page.generate(); expect(api.post).not.toHaveBeenCalled();
    api.get.mockClear(); api.get.mockImplementation((url: string) => Promise.resolve(url === '/jobs' ? [{ ...batch, result: { total: 2, processed: 1 } }] : [material]));
    await page.refresh(); expect(api.get).toHaveBeenCalledWith('/topic-guides?contestId=contest'); fixture.destroy();
  });
});
