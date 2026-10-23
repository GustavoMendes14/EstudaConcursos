import { TestBed } from '@angular/core/testing';
import { describe, it, expect, vi } from 'vitest';
import { Api } from '../core/api';
import { Job } from '../core/models';
import { JobsPanel } from './jobs';

const failedJob = (): Job => ({
  id: 'job-fixture', kind: 'AnalyzeNotice', status: 'Failed', attempts: 1,
  createdAt: '2026-10-21T02:00:00Z', error: 'Os créditos da API acabaram.',
  result: { errorDetails: {
    provider: 'OpenAI', model: 'gpt-6.1-sol', httpStatus: 429, code: 'credit_balance_exhausted',
    type: 'insufficient_quota', parameter: null, requestId: 'req_fixture',
    message: 'No credits remaining. <img src=x onerror="alert(1)">',
  } },
});

describe('Diagnóstico dos processamentos', () => {
  it('separa fontes localizadas de questões verificadas e mantém os links recolhidos', async () => {
    const job: Job = { ...failedJob(), kind: 'SearchSources', status: 'Partial', error: null,
      result: { imported: 0, requested: 10, missing: 10, sources: [{ title: 'Fonte fixture', url: 'https://example.test', description: 'Documento' }] } };
    await TestBed.configureTestingModule({ imports: [JobsPanel], providers: [{ provide: Api, useValue: { get: vi.fn().mockResolvedValue([job]) } }] }).compileComponents();
    const fixture = TestBed.createComponent(JobsPanel); fixture.detectChanges(); await fixture.whenStable(); fixture.detectChanges();
    const root: HTMLElement = fixture.nativeElement;
    expect(root.querySelector('.search-metrics')?.textContent).toContain('0questões salvas');
    expect(root.querySelector('.search-metrics')?.textContent).toContain('1fontes localizadas');
    expect(root.querySelector<HTMLDetailsElement>('.job-sources')?.open).toBe(false); fixture.destroy();
  });
  it.each(['SearchSources', 'ResearchContest'] as const)('pausa, retoma e cancela %s após confirmação do servidor', async (kind) => {
    const active: Job = { ...failedJob(), kind, status: 'Processing', error: null, result: null };
    let finish!: (value: unknown) => void;
    const api = { get: vi.fn().mockResolvedValue([active]), post: vi.fn().mockReturnValue(new Promise(resolve => { finish = resolve; })) };
    await TestBed.configureTestingModule({ imports: [JobsPanel], providers: [{ provide: Api, useValue: api }] }).compileComponents();
    const fixture = TestBed.createComponent(JobsPanel); fixture.detectChanges(); await fixture.whenStable(); fixture.detectChanges();
    const root: HTMLElement = fixture.nativeElement;
    const pause = Array.from(root.querySelectorAll('button')).find(b => b.textContent?.trim() === 'Pausar busca')!;
    pause.click(); fixture.detectChanges();
    expect(pause.getAttribute('aria-busy')).toBe('true'); expect(pause.disabled).toBe(true);
    expect(fixture.componentInstance.notice()).toBe('');
    await fixture.componentInstance.control(active, 'pause'); expect(api.post).toHaveBeenCalledTimes(1);
    const paused: Job = { ...active, status: 'Paused', result: { failed: 1 } };
    api.get.mockResolvedValue([paused]); finish(paused);
    await vi.waitFor(() => expect(fixture.componentInstance.busyId()).toBe('')); fixture.detectChanges();
    expect(api.post).toHaveBeenCalledWith('/jobs/job-fixture/pause');
    expect(root.textContent).toContain('Pausada'); expect(root.textContent).toContain('Retomar busca');
    expect(root.textContent).not.toContain('Tentar novamente');
    api.post.mockResolvedValue({}); api.get.mockResolvedValue([active]);
    Array.from(root.querySelectorAll('button')).find(b => b.textContent?.trim() === 'Retomar busca')!.click();
    await vi.waitFor(() => expect(fixture.componentInstance.busyId()).toBe('')); fixture.detectChanges(); expect(api.post).toHaveBeenCalledWith('/jobs/job-fixture/resume');
    const cancelled: Job = { ...active, status: 'Cancelled', result: { failed: 1 } };
    api.get.mockResolvedValue([cancelled]);
    Array.from(root.querySelectorAll('button')).find(b => b.textContent?.trim() === 'Cancelar busca')!.click();
    await vi.waitFor(() => expect(fixture.componentInstance.busyId()).toBe('')); fixture.detectChanges(); expect(api.post).toHaveBeenCalledWith('/jobs/job-fixture/cancel');
    expect(root.textContent).toContain('Cancelada'); expect(root.textContent).toContain('Questões e fontes já salvas');
    expect(root.textContent).not.toContain('Retomar busca'); expect(root.textContent).not.toContain('Tentar novamente'); fixture.destroy();
  });
  it('permite cancelar um tema e impede retomar isoladamente um tema de lote pausado', async () => {
    const parent: Job = { ...failedJob(), id: 'batch', kind: 'ResearchContest', status: 'Paused', error: null, result: { total: 1, paused: 1, running: 0, queued: 0 } };
    const child: Job = { ...parent, id: 'child', kind: 'SearchSources', parentJobId: 'batch', label: 'Matemática', result: null };
    const api = { get: vi.fn().mockImplementation((url: string) => Promise.resolve(url === '/jobs/batch' ? { ...parent, children: [child] } : [parent])), post: vi.fn().mockResolvedValue({}) };
    await TestBed.configureTestingModule({ imports: [JobsPanel], providers: [{ provide: Api, useValue: api }] }).compileComponents();
    const fixture = TestBed.createComponent(JobsPanel); fixture.detectChanges(); await fixture.whenStable();
    await fixture.componentInstance.loadChildren('batch'); fixture.detectChanges();
    const article = fixture.nativeElement.querySelector('.notice-topic') as HTMLElement;
    expect(article.textContent).toContain('Cancelar busca'); expect(article.textContent).not.toContain('Retomar busca');
    expect(fixture.nativeElement.textContent).toContain('1 pausadas'); article.querySelector<HTMLButtonElement>('button')!.click();
    await fixture.whenStable(); expect(api.post).toHaveBeenCalledWith('/jobs/child/cancel'); fixture.destroy();
  });
  it('informa erro ao controlar a busca sem confirmar uma alteração que falhou', async () => {
    const job: Job = { ...failedJob(), kind: 'SearchSources', status: 'Queued', error: null, result: null };
    const api = { get: vi.fn().mockResolvedValue([job]), post: vi.fn().mockRejectedValue(new Error('Busca alterada por outra solicitação')) };
    await TestBed.configureTestingModule({ imports: [JobsPanel], providers: [{ provide: Api, useValue: api }] }).compileComponents();
    const fixture = TestBed.createComponent(JobsPanel); fixture.detectChanges(); await fixture.whenStable();
    await fixture.componentInstance.control(job, 'cancel'); fixture.detectChanges();
    expect(fixture.componentInstance.notice()).toBe(''); expect(fixture.componentInstance.busyId()).toBe('');
    expect(fixture.nativeElement.textContent).toContain('Busca alterada por outra solicitação');
    expect(fixture.nativeElement.textContent).toContain('Cancelar busca'); fixture.destroy();
  });
  it('diferencia tarefas na fila de tarefas em execução e explica a espera por um processador', async () => {
    const parent: Job = { ...failedJob(), id: 'waiting-research', kind: 'ResearchContest', status: 'Processing', error: null,
      result: { total: 100, processed: 0, failed: 0, queued: 100, running: 0 } };
    const api = { get: vi.fn().mockResolvedValue([parent]) };
    await TestBed.configureTestingModule({ imports: [JobsPanel], providers: [{ provide: Api, useValue: api }] }).compileComponents();
    const fixture = TestBed.createComponent(JobsPanel); fixture.detectChanges(); await fixture.whenStable(); fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('100 na fila · 0 em execução');
    expect(fixture.nativeElement.textContent).toContain('Aguardando um processador disponível');
    api.get.mockResolvedValue([{ ...parent, result: { ...parent.result, queued: 99, running: 1 } }]);
    await fixture.componentInstance.load(); fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('99 na fila · 1 em execução');
    expect(fixture.nativeElement.textContent).not.toContain('Aguardando um processador disponível'); fixture.destroy();
  });
  it('mostra a busca de todos os temas na aba de questões e o resultado parcial de cada tema', async () => {
    const child: Job = { ...failedJob(), id: 'topic-search', kind: 'SearchSources', status: 'Partial', error: null,
      label: 'Matemática', result: { message: '7 de 10 questões verificadas. Busca parcial: faltam 3.' } };
    const parent: Job = { ...failedJob(), id: 'research', kind: 'ResearchContest', status: 'Partial', error: null,
      result: { total: 1, processed: 1, failed: 0 } };
    const api = { get: vi.fn().mockImplementation((url: string) => Promise.resolve(url === '/jobs/research' ? { ...parent, children: [child] } : [parent])) };
    await TestBed.configureTestingModule({ imports: [JobsPanel], providers: [{ provide: Api, useValue: api }] }).compileComponents();
    const fixture = TestBed.createComponent(JobsPanel); fixture.detectChanges(); await fixture.whenStable(); fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('Busca de questões por tema do concurso');
    await fixture.componentInstance.loadChildren('research', true); fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('Matemática'); expect(fixture.nativeElement.textContent).toContain('faltam 3');
    expect(fixture.nativeElement.textContent).toContain('Concluído parcialmente'); fixture.destroy();
  });
  it('exibe nova tentativa nas falhas de um lote ativo e em tarefas com mais de três execuções', async () => {
    const child: Job = { ...failedJob(), id: 'child', kind: 'GenerateSimulationPart', attempts: 8, parentJobId: 'batch', label: 'Matemática' };
    const parent: Job = { ...failedJob(), id: 'batch', kind: 'GenerateSimulation', attempts: 5, status: 'Processing', error: null,
      result: { total: 3, processed: 2, failed: 1 } };
    const api = { get: vi.fn().mockImplementation((url: string) => Promise.resolve(url === '/jobs/batch' ? { ...parent, children: [child] } : [parent])) };
    await TestBed.configureTestingModule({ imports: [JobsPanel], providers: [{ provide: Api, useValue: api }] }).compileComponents();
    const fixture = TestBed.createComponent(JobsPanel); fixture.componentRef.setInput('mode', 'simulations');
    fixture.detectChanges(); await fixture.whenStable(); fixture.detectChanges();
    const root: HTMLElement = fixture.nativeElement;
    expect(root.textContent).toContain('Tentar novamente tarefas com falha');
    await fixture.componentInstance.loadChildren('batch', true); fixture.detectChanges();
    expect(root.querySelector('.notice-topic button')?.textContent).toContain('Tentar novamente');
    expect(root.querySelectorAll('.job-retry-actions button').length).toBe(1); fixture.destroy();
  });
  it('aguarda a confirmação do servidor e bloqueia cliques repetidos ao reprocessar', async () => {
    const failed: Job = { ...failedJob(), attempts: 9 };
    const queued: Job = { ...failed, status: 'Queued', error: null, result: null };
    let finish!: (value: unknown) => void;
    const api = { get: vi.fn().mockResolvedValue([failed]), post: vi.fn().mockReturnValue(new Promise(resolve => { finish = resolve; })) };
    await TestBed.configureTestingModule({ imports: [JobsPanel], providers: [{ provide: Api, useValue: api }] }).compileComponents();
    const fixture = TestBed.createComponent(JobsPanel); fixture.componentRef.setInput('mode', 'notices');
    fixture.detectChanges(); await fixture.whenStable();
    const pending = fixture.componentInstance.retry(failed); fixture.detectChanges();
    const button = fixture.nativeElement.querySelector('button[aria-busy="true"]') as HTMLButtonElement;
    expect(button.disabled).toBe(true); expect(button.textContent).toContain('Agendando nova tentativa');
    expect(fixture.componentInstance.notice()).toBe('');
    await fixture.componentInstance.retry(failed); expect(api.post).toHaveBeenCalledTimes(1);
    api.get.mockResolvedValue([queued]); finish(queued); await pending; fixture.detectChanges();
    expect(fixture.componentInstance.notice()).toContain('Nova tentativa agendada');
    expect(fixture.nativeElement.textContent).toContain('Na fila');
    expect(fixture.nativeElement.querySelector('button[aria-busy="true"]')).toBeNull(); fixture.destroy();
  });
  it('mantém o botão disponível e informa o erro se não conseguir agendar a nova tentativa', async () => {
    const failed: Job = { ...failedJob(), attempts: 8 };
    const api = { get: vi.fn().mockResolvedValue([failed]), post: vi.fn().mockRejectedValue(new Error('Banco indisponível')) };
    await TestBed.configureTestingModule({ imports: [JobsPanel], providers: [{ provide: Api, useValue: api }] }).compileComponents();
    const fixture = TestBed.createComponent(JobsPanel); fixture.componentRef.setInput('mode', 'notices');
    fixture.detectChanges(); await fixture.whenStable();
    await fixture.componentInstance.retry(failed); fixture.detectChanges();
    expect(fixture.componentInstance.notice()).toBe(''); expect(fixture.componentInstance.error()).toBe('Banco indisponível');
    expect(fixture.componentInstance.busyId()).toBe(''); expect(fixture.nativeElement.textContent).toContain('Tentar novamente'); fixture.destroy();
  });
  it('mostra a causa e os detalhes da falha como texto e limpa os detalhes ao tentar novamente', async () => {
    const failed = failedJob();
    const queued: Job = { ...failed, status: 'Queued', error: null, result: null };
    const api = { get: vi.fn().mockResolvedValue([failed]), post: vi.fn().mockResolvedValue({}) };
    await TestBed.configureTestingModule({ imports: [JobsPanel], providers: [{ provide: Api, useValue: api }] }).compileComponents();
    const fixture = TestBed.createComponent(JobsPanel);
    fixture.componentRef.setInput('mode', 'notices');
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();
    const root: HTMLElement = fixture.nativeElement;
    expect(root.textContent).toContain('Os créditos da API acabaram.');
    root.querySelector('summary')!.click();
    expect(root.querySelector('details')!.open).toBe(true);
    expect(root.textContent).toContain('credit_balance_exhausted');
    expect(root.textContent).toContain('req_fixture');
    expect(root.textContent).toContain('429');
    expect(root.querySelector('img')).toBeNull();
    expect(root.querySelector<HTMLAnchorElement>('a')!.href).toContain('/billing/');
    api.get.mockResolvedValue([queued]);
    await fixture.componentInstance.retry(failed);
    fixture.detectChanges();
    expect(api.post).toHaveBeenCalledWith('/jobs/job-fixture/retry');
    expect(root.querySelector('details')).toBeNull();
    expect(root.textContent).toContain('Na fila');
  });

  it('preserva falhas antigas e explica quando o diagnóstico não foi registrado', async () => {
    const old: Job = { ...failedJob(), result: null, error: 'O provedor de IA não conseguiu concluir a solicitação. Confira a configuração e tente novamente.' };
    await TestBed.configureTestingModule({ imports: [JobsPanel], providers: [{ provide: Api, useValue: { get: vi.fn().mockResolvedValue([old]) } }] }).compileComponents();
    const fixture = TestBed.createComponent(JobsPanel);
    fixture.componentRef.setInput('mode', 'notices');
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('Esta tentativa não registrou o motivo');
    expect(fixture.nativeElement.textContent).toContain('job-fixture');
  });
});
