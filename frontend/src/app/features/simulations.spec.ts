import { TestBed } from '@angular/core/testing';
import { ActivatedRoute, convertToParamMap, provideRouter, Router } from '@angular/router';
import { signal } from '@angular/core';
import { of } from 'rxjs';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { Api, ApiError } from '../core/api';
import { Contests } from '../core/contests';
import { Simulation, SimulationSummary } from '../core/models';
import { SimulationsPage } from './simulations';

const sample = (): Simulation => ({ id: 'simulation', contestId: 'contest', startedAt: '2026-10-21T00:00:00Z', finishedAt: null, deadline: null,
  plan: { totalQuestions: 1, durationMinutes: 0, sections: [{ name: 'Matemática', count: 1, weight: 2, topicIds: ['topic'], page: 1, evidence: '' }], notes: '' }, result: null,
  items: [{ id: 'item', questionId: 'question', position: 0, version: 1, statement: 'Questão sintética: dois mais dois?', origin: 'AiGenerated', board: 'Fixture', exam: '', role: '',
    year: null, sourceUrl: null, sourceReference: null, alternatives: [{ id: 'a', position: 0, text: 'Três' }, { id: 'b', position: 1, text: 'Quatro' }], topicIds: ['topic'],
    selectedAlternativeId: null, correctAlternativeId: null, isCorrect: null, answeredAt: null, explanation: null }],
});
describe('Simulados', () => {
  const api = { get: vi.fn(), post: vi.fn() };
  beforeEach(async () => {
    vi.resetAllMocks();
    api.get.mockResolvedValue(sample());
    await TestBed.configureTestingModule({ imports: [SimulationsPage], providers: [provideRouter([]),
      { provide: ActivatedRoute, useValue: { paramMap: of(convertToParamMap({ id: 'simulation' })) } },
      { provide: Api, useValue: api },
      { provide: Contests, useValue: { id: signal('contest'), selected: signal(null), items: signal([]) } },
    ] }).compileComponents();
  });
  it('aguarda o servidor salvar sem mostrar correção durante a prova', async () => {
    const fixture = TestBed.createComponent(SimulationsPage), page = fixture.componentInstance;
    await fixture.whenStable();
    let done!: (value: Simulation) => void;
    api.post.mockReturnValue(new Promise<Simulation>(resolve => { done = resolve; }));
    const pending = page.answer('b');
    expect(page.answered()).toBe(0); expect(page.busy()).toBe(true);
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelectorAll('button[aria-busy="true"]').length).toBe(1);
    expect(fixture.nativeElement.textContent).toContain('Salvando resposta…');
    await page.answer('b'); expect(api.post).toHaveBeenCalledTimes(1);
    const answered = sample(); answered.items[0].selectedAlternativeId = 'b'; done(answered);
    await pending; fixture.detectChanges();
    expect(page.answered()).toBe(1);
    expect(fixture.nativeElement.textContent).toContain('Resposta salva. O gabarito será exibido ao finalizar.');
    expect(fixture.nativeElement.textContent).not.toContain('Você acertou');
    expect(fixture.nativeElement.textContent).not.toContain('Sua nota:');
    fixture.destroy();
  });
  it('mantém a questão aberta quando falha o salvamento', async () => {
    const fixture = TestBed.createComponent(SimulationsPage), page = fixture.componentInstance;
    await fixture.whenStable(); api.post.mockRejectedValue(new ApiError('Falha ao salvar', 503));
    await page.answer('b');
    expect(page.answered()).toBe(0); expect(page.active()?.selectedAlternativeId).toBeNull();
    expect(page.error()).toBe('Falha ao salvar'); expect(page.busy()).toBe(false);
    fixture.detectChanges(); expect(fixture.nativeElement.querySelector('button[aria-busy="true"]')).toBeNull(); fixture.destroy();
  });
  it('pinta os números de acertos, erros e questões em branco só após finalizar e informa o estado sem depender da cor', async () => {
    const fixture = TestBed.createComponent(SimulationsPage), page = fixture.componentInstance; await fixture.whenStable();
    const session = sample(), item = session.items[0];
    session.items = [{ ...item, selectedAlternativeId: 'b', isCorrect: true }, { ...item, id: 'wrong', selectedAlternativeId: 'a', isCorrect: false }, { ...item, id: 'blank' }];
    page.session.set(session); fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('.answer-correct')).toBeNull();
    expect(fixture.nativeElement.querySelector('.answer-incorrect')).toBeNull();
    page.session.set({ ...session, finishedAt: '2026-10-22T01:00:00Z' }); fixture.detectChanges();
    const buttons = fixture.nativeElement.querySelectorAll('.question-navigation button') as NodeListOf<HTMLButtonElement>;
    expect(buttons[0].classList.contains('answer-correct')).toBe(true); expect(buttons[0].getAttribute('aria-label')).toContain('acerto');
    expect(buttons[1].classList.contains('answer-incorrect')).toBe(true); expect(buttons[1].getAttribute('aria-label')).toContain('erro');
    expect(buttons[2].classList.contains('answer-blank')).toBe(true); expect(buttons[2].getAttribute('aria-label')).toContain('em branco');
    buttons[1].click(); fixture.detectChanges(); expect(page.index()).toBe(1);
    expect(fixture.nativeElement.textContent).toContain('Você errou.'); fixture.destroy();
  });
  it('cria uma nova tentativa após confirmação do servidor sem apagar o resultado original e bloqueia reenvio', async () => {
    const fixture = TestBed.createComponent(SimulationsPage), page = fixture.componentInstance; await fixture.whenStable();
    const previous = { ...sample(), finishedAt: '2026-10-22T01:00:00Z' }; page.session.set(previous);
    const navigate = vi.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);
    let done!: (session: Simulation) => void; api.post.mockReturnValueOnce(new Promise<Simulation>(resolve => { done = resolve; }));
    const pending = page.retake(previous.id); fixture.detectChanges();
    expect(page.session()).toBe(previous); expect(page.busy()).toBe(true); expect(page.success()).toBe('');
    await page.retake(previous.id); expect(api.post).toHaveBeenCalledTimes(1);
    const next: Simulation = { ...sample(), id: 'retake', startedAt: null, items: [] }; done(next); await pending;
    expect(api.post).toHaveBeenCalledWith('/simulations/simulation/retake');
    expect(navigate).toHaveBeenCalledWith(['/simulados', 'retake']); expect(page.session()?.id).toBe('retake');
    expect(previous.finishedAt).toBeTruthy(); expect(page.success()).toContain('tentativa anterior'); fixture.destroy();
  });
  it('exibe a nota e as explicações somente após finalizar', async () => {
    const fixture = TestBed.createComponent(SimulationsPage), page = fixture.componentInstance;
    await fixture.whenStable(); const finished = sample(); finished.finishedAt = '2026-10-21T01:00:00Z';
    finished.items[0] = { ...finished.items[0], selectedAlternativeId: 'b', correctAlternativeId: 'b', isCorrect: true, explanation: 'Explicação: a soma resulta em quatro.' };
    finished.result = { score: 100, earned: 2, maximum: 2, correct: 1, unanswered: 0, feedback: 'Mantenha a prática.',
      sections: [{ name: 'Matemática', total: 1, answered: 1, correct: 1, earned: 2, maximum: 2, feedback: 'Revise os conceitos.' }] };
    api.post.mockResolvedValue(finished); await page.finish(); fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('Sua nota: 100 / 100');
    expect(fixture.nativeElement.textContent).toContain('Explicação: a soma resulta em quatro.');
    expect(fixture.nativeElement.textContent).toContain('Revise os conceitos.'); fixture.destroy();
  });
  it('cada clique deliberado solicita uma nova prova completa e mantém a configuração', async () => {
    const fixture = TestBed.createComponent(SimulationsPage), page = fixture.componentInstance;
    await fixture.whenStable(); page.plan = sample().plan; page.confirmed = true; page.session.set(null); page.configuring.set(true);
    let done!: (value: unknown) => void;
    api.post.mockReturnValueOnce(new Promise(resolve => { done = resolve; })).mockResolvedValueOnce({ id: 'second-proof-job' });
    api.get.mockResolvedValue([]);
    const first = page.generate(); fixture.detectChanges();
    const pendingButton = fixture.nativeElement.querySelector('button[aria-busy="true"]') as HTMLButtonElement;
    expect(pendingButton.textContent).toContain('Solicitando nova prova…'); expect(pendingButton.disabled).toBe(true);
    await page.generate(); expect(api.post).toHaveBeenCalledTimes(1);
    done({ id: 'first-proof-job' }); await first; fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('button[aria-busy="true"]')).toBeNull();
    await page.generate();
    expect(api.post).toHaveBeenCalledTimes(2);
    expect(api.post).toHaveBeenNthCalledWith(1, '/simulations', { contestId: 'contest', plan: sample().plan });
    expect(api.post).toHaveBeenNthCalledWith(2, '/simulations', { contestId: 'contest', plan: sample().plan });
    expect(page.confirmed).toBe(true); expect(page.configuring()).toBe(false);
    expect(page.success()).toContain('Nova prova em geração'); fixture.destroy();
  });
  it('permite gerar uma prova completa com um clique sem configurar o plano manualmente', async () => {
    const fixture = TestBed.createComponent(SimulationsPage), page = fixture.componentInstance;
    await fixture.whenStable();
    api.post.mockResolvedValue({ id: 'auto-proof-job', kind: 'PrepareSimulation' });
    api.get.mockImplementation((url: string) => Promise.resolve(url.startsWith('/simulations/template') ? null : []));
    expect(page.confirmed).toBe(false);
    await page.generate(false);
    expect(api.post).toHaveBeenCalledWith('/simulations', { contestId: 'contest' });
    expect(page.success()).toContain('Nova prova em geração'); fixture.destroy();
  });
  it('restaura a configuração confirmada para gerar outra prova e filtra o histórico por status', async () => {
    const fixture = TestBed.createComponent(SimulationsPage), page = fixture.componentInstance;
    await fixture.whenStable(); page.session.set(null);
    const summaries: SimulationSummary[] = [
      { id: 'pending', createdAt: '2026-10-21T00:00:00Z', startedAt: null, finishedAt: null, total: 1, status: 'Pending' },
      { id: 'finished', createdAt: '2026-10-21T01:00:00Z', startedAt: '2026-10-21T01:01:00Z', finishedAt: '2026-10-21T01:02:00Z', total: 2, status: 'Finished' },
    ];
    api.get.mockImplementation((url: string) => Promise.resolve(url.startsWith('/simulations/template') ? sample().plan :
      url.startsWith('/simulations?') ? summaries : []));
    await page.changeContest(); fixture.detectChanges(); await fixture.whenStable(); fixture.detectChanges();
    expect(page.confirmed).toBe(true); expect(page.configuring()).toBe(false);
    expect(fixture.nativeElement.textContent).toContain('Gerar novo simulado com IA');
    expect(fixture.nativeElement.textContent).toContain('Pendente para fazer'); expect(fixture.nativeElement.textContent).toContain('Finalizado');
    page.statusFilter.set('Pending'); fixture.detectChanges();
    expect(page.visibleSimulations().map(s => s.id)).toEqual(['pending']);
    expect(fixture.nativeElement.querySelectorAll('.simulation-list').length).toBe(1); fixture.destroy();
  });
});
