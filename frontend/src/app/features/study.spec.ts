import { TestBed } from '@angular/core/testing';
import { ActivatedRoute, convertToParamMap, provideRouter, Router } from '@angular/router';
import { BehaviorSubject, of } from 'rxjs';
import { Api, ApiError } from '../core/api';
import { StudyPage } from './study';
import { StudySession } from '../core/models';
import { Contests } from '../core/contests';
import { JobsPanel } from '../shared/jobs';
import { By } from '@angular/platform-browser';
import { describe, it, expect, beforeEach, vi } from 'vitest';

const sample = (): StudySession => ({
  id: 'session',
  createdAt: '2026-10-20T06:00:00Z',
  items: [
    {
      id: 'item',
      questionId: 'question',
      position: 0,
      version: 1,
      statement: 'Questão sintética de teste: quanto é dois mais dois?',
      origin: 'AiGenerated',
      board: 'Fixture',
      exam: '',
      role: '',
      year: null,
      sourceUrl: null,
      sourceReference: null,
      alternatives: [
        { id: 'a', position: 0, text: 'Três' },
        { id: 'b', position: 1, text: 'Quatro' },
      ],
      topicIds: [],
      selectedAlternativeId: null,
      correctAlternativeId: null,
      isCorrect: null,
      answeredAt: null,
      explanation: null,
      preparedExplanation: null,
    },
  ],
});

describe('Gerar questões na Hora de estudar', () => {
  const api = { get: vi.fn(), post: vi.fn() };
  const topics = [
    { id: 'portugues', name: 'Português', parentId: null, questionCount: 0 },
    { id: 'ortografia', name: 'Ortografia', parentId: 'portugues', questionCount: 0 },
    { id: 'matematica', name: 'Matemática', parentId: null, questionCount: 2 },
  ];
  beforeEach(async () => {
    vi.resetAllMocks(); localStorage.clear();
    api.get.mockImplementation((url: string) => Promise.resolve(
      url === '/notices' ? [{ id: 'first', title: 'Primeiro concurso', board: 'VUNESP', role: '' },
        { id: 'second', title: 'Segundo concurso', board: 'FGV', role: '' }] :
      url === '/topics?contestId=first' ? topics : url === '/topics?contestId=second' ?
        [{ id: 'direito', name: 'Direito Constitucional', parentId: null, questionCount: 1 }] :
      url.startsWith('/study/summary') ? { totalAvailable: 12, unanswered: 5, wrongAnswers: 3, dueForReview: 4 } :
      url === '/capabilities' ? { ai: true } : []));
    api.post.mockResolvedValue({ id: 'generation' });
    await TestBed.configureTestingModule({ imports: [StudyPage], providers: [provideRouter([]),
      { provide: ActivatedRoute, useValue: { paramMap: of(convertToParamMap({})) } },
      { provide: Api, useValue: api }] }).compileComponents();
    vi.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);
  });

  it('mostra todos os temas e suas disciplinas, inclusive os que ainda não têm questões, e troca de concurso', async () => {
    const fixture = TestBed.createComponent(StudyPage), page = fixture.componentInstance;
    await fixture.whenStable(); fixture.detectChanges();
    const root: HTMLElement = fixture.nativeElement;
    expect(root.querySelectorAll('.study-topic')).toHaveLength(3);
    expect(root.querySelector('[data-topic-id="ortografia"]')?.textContent).toContain('Português');
    expect(root.querySelector('[data-topic-id="portugues"]')?.textContent).toContain('0 questões');
    expect(root.querySelectorAll('[data-action="generate-topic"]')).toHaveLength(3);
    page.selectTopic('portugues'); page.topicQuery.set('Ortografia');
    const picker = root.querySelector<HTMLSelectElement>('[aria-label="Concurso selecionado"]')!;
    picker.value = 'second'; picker.dispatchEvent(new Event('change'));
    await fixture.whenStable(); fixture.detectChanges();
    expect(page.selectedTopics).toEqual([]); expect(page.topicQuery()).toBe('');
    expect(root.querySelectorAll('.study-topic')).toHaveLength(1);
    expect(root.textContent).toContain('Direito Constitucional'); expect(root.textContent).not.toContain('Ortografia');
    expect(api.get).toHaveBeenCalledWith('/topics?contestId=second'); fixture.destroy();
  });

  it('gera para o tema clicado e deixa a sessão pronta para estudar questões de IA desse tema', async () => {
    const fixture = TestBed.createComponent(StudyPage), page = fixture.componentInstance;
    await fixture.whenStable(); fixture.detectChanges();
    fixture.nativeElement.querySelector('[data-topic-id="ortografia"] [data-action="generate-topic"]').click();
    await fixture.whenStable(); fixture.detectChanges();
    expect(api.post).toHaveBeenCalledWith('/questions/generate', {
      topicId: 'ortografia', contestId: 'first', allTopics: false, board: 'VUNESP', count: 5,
    });
    expect(page.selectedTopics).toEqual(['ortografia']); expect(page.origin).toBe('AiGenerated');
    expect(page.generationMessage()).toContain('Ortografia');
    api.post.mockResolvedValueOnce(sample());
    fixture.nativeElement.querySelector('[data-action="start-study"]').click(); await fixture.whenStable();
    expect(api.post).toHaveBeenLastCalledWith('/study/sessions', {
      topicIds: ['ortografia'], origin: 'AiGenerated', count: 10, contestId: 'first', mode: 'Random',
    });
    expect(TestBed.inject(Router).navigate).toHaveBeenCalledWith(['/estudar', 'session']); fixture.destroy();
  });

  it('gera para todos os temas, com quantidade por tema e total visível, mesmo com a lista filtrada', async () => {
    const fixture = TestBed.createComponent(StudyPage), page = fixture.componentInstance;
    await fixture.whenStable(); fixture.detectChanges(); await fixture.whenStable();
    const root: HTMLElement = fixture.nativeElement;
    const quantity = root.querySelector<HTMLSelectElement>('[name="generationCount"]')!;
    quantity.value = quantity.options[1].value; quantity.dispatchEvent(new Event('change'));
    page.topicQuery.set('Ortografia'); page.selectTopic('portugues');
    await fixture.whenStable(); fixture.detectChanges();
    expect(root.querySelectorAll('.study-topic')).toHaveLength(1);
    expect(root.querySelector('.generation-total')?.textContent).toContain('3 temas × 2 questões = 6');
    root.querySelector<HTMLButtonElement>('[data-action="generate-all"]')!.click(); await fixture.whenStable();
    expect(api.post).toHaveBeenCalledWith('/questions/generate', {
      topicId: '00000000-0000-0000-0000-000000000000', contestId: 'first', allTopics: true, board: 'VUNESP', count: 2,
    });
    expect(page.selectedTopics).toEqual([]); expect(page.generationMessage()).toContain('todos os temas'); fixture.destroy();
  });

  it.each([false, true])('permite escolher vinte questões por tema na geração individual/em lote (%s)', async allTopics => {
    const fixture = TestBed.createComponent(StudyPage), page = fixture.componentInstance;
    await fixture.whenStable(); fixture.detectChanges(); await fixture.whenStable();
    const root: HTMLElement = fixture.nativeElement;
    const quantity = root.querySelector<HTMLSelectElement>('[name="generationCount"]')!;
    expect(quantity.options).toHaveLength(20);
    quantity.value = quantity.options[19].value; quantity.dispatchEvent(new Event('change'));
    await fixture.whenStable(); fixture.detectChanges();
    expect(root.querySelector('.generation-total')?.textContent).toContain('3 temas × 20 questões = 60');
    const button = root.querySelector<HTMLButtonElement>(allTopics ? '[data-action="generate-all"]' :
      '[data-topic-id="ortografia"] [data-action="generate-topic"]')!;
    expect(button.disabled).toBe(false); button.click(); await fixture.whenStable();
    expect(api.post).toHaveBeenCalledWith('/questions/generate', expect.objectContaining({ count: 20, allTopics,
      topicId: allTopics ? '00000000-0000-0000-0000-000000000000' : 'ortografia' }));
    api.post.mockClear(); page.generationCount = 21;
    expect(page.canGenerate()).toBe(false); await page.generate(); expect(api.post).not.toHaveBeenCalled();
    fixture.destroy();
  });

  it('mostra o envio sem confirmar antes da resposta, impede clique repetido e permite recuperar uma falha', async () => {
    const fixture = TestBed.createComponent(StudyPage), page = fixture.componentInstance;
    await fixture.whenStable();
    let reject!: (reason: Error) => void;
    api.post.mockReturnValueOnce(new Promise((_, fail) => { reject = fail; }));
    const pending = page.generate('portugues'); fixture.detectChanges();
    expect(page.generationMessage()).toBe('');
    expect(fixture.nativeElement.querySelector('[data-topic-id="portugues"] button').getAttribute('aria-busy')).toBe('true');
    expect(fixture.nativeElement.querySelector('[data-action="generate-all"]').disabled).toBe(true);
    await page.generate(); expect(api.post).toHaveBeenCalledTimes(1);
    reject(new Error('Limite da conta')); await pending; fixture.detectChanges();
    expect(page.error()).toBe('Limite da conta'); expect(page.generating()).toBe('');
    expect(page.generationMessage()).toBe(''); expect(page.topics()).toHaveLength(3);
    await page.generate('portugues'); expect(api.post).toHaveBeenCalledTimes(2); fixture.destroy();
  });

  it('atualiza os totais quando as questões são salvas pelo processamento', async () => {
    const fixture = TestBed.createComponent(StudyPage), page = fixture.componentInstance;
    await fixture.whenStable(); fixture.detectChanges();
    const panel = fixture.debugElement.query(By.directive(JobsPanel)).componentInstance as JobsPanel;
    const previous = api.get.getMockImplementation()!;
    api.get.mockImplementation((url: string) => url === '/jobs' ? Promise.resolve([{
      id: 'done', kind: 'GenerateQuestions', contestId: 'first', status: 'Completed',
      attempts: 1, createdAt: '2026-11-30T12:00:00Z', error: null, result: { accepted: 5 },
    }]) : url === '/topics?contestId=first' ? Promise.resolve(topics.map(t => ({ ...t, questionCount: 5 }))) : previous(url));
    await panel.load(); await fixture.whenStable(); fixture.detectChanges();
    expect(page.topics()[0].questionCount).toBe(5);
    expect(fixture.nativeElement.querySelector('[data-topic-id="portugues"]').textContent).toContain('5 questões');
    expect(fixture.nativeElement.textContent).toContain('Concluído'); fixture.destroy();
  });

  it('ignora temas de uma seleção antiga que terminar de carregar depois do concurso atual', async () => {
    const fixture = TestBed.createComponent(StudyPage), page = fixture.componentInstance;
    await fixture.whenStable();
    let finish!: (value: unknown) => void;
    api.get.mockReturnValueOnce(new Promise(resolve => { finish = resolve; }));
    const old = page.refreshTopics();
    TestBed.inject(Contests).choose('second'); await page.changeContest();
    finish(topics); await old;
    expect(page.topics().map(t => t.id)).toEqual(['direito']);
    await page.generate('portugues'); expect(api.post).not.toHaveBeenCalled(); fixture.destroy();
  });

  it('não mostra confirmação da geração de outro concurso após trocar de seleção', async () => {
    const fixture = TestBed.createComponent(StudyPage), page = fixture.componentInstance;
    await fixture.whenStable();
    let finish!: (value: unknown) => void;
    api.post.mockReturnValueOnce(new Promise(resolve => { finish = resolve; }));
    const pending = page.generate('portugues');
    TestBed.inject(Contests).choose('second'); await page.changeContest();
    finish({ id: 'old' }); await pending;
    expect(page.generationMessage()).toBe(''); expect(page.selectedTopics).toEqual([]);
    expect(page.topics()[0].id).toBe('direito'); fixture.destroy();
  });

  it('mostra somente gerações do concurso atual no acompanhamento e ignora o avanço de outros concursos', async () => {
    const fixture = TestBed.createComponent(StudyPage);
    await fixture.whenStable(); fixture.detectChanges();
    const panel = fixture.debugElement.query(By.directive(JobsPanel)).componentInstance as JobsPanel;
    const job = { id: 'current', kind: 'GenerateQuestions' as const, contestId: 'first', status: 'Processing' as const,
      attempts: 1, createdAt: '2026-11-30T12:00:00Z', error: null, result: { accepted: 0 } };
    const jobs = [job, { ...job, id: 'other', contestId: 'second' }, { ...job, id: 'legacy', contestId: null },
      { ...job, id: 'research', kind: 'SearchSources' as const }, { ...job, id: 'batch', kind: 'GenerateAllTopics' as const }];
    const previous = api.get.getMockImplementation()!;
    api.get.mockImplementation((url: string) => url === '/jobs' ? Promise.resolve(structuredClone(jobs)) : previous(url));
    await panel.load();
    expect(panel.visible().map(j => j.id)).toEqual(['current', 'batch']);
    const changed = vi.fn(); panel.questionsSaved.subscribe(changed);
    jobs[1].result = { accepted: 5 };
    await panel.load(); expect(changed).not.toHaveBeenCalled();
    jobs[0].result = { accepted: 1 };
    await panel.load(); expect(changed).toHaveBeenCalledTimes(1); fixture.destroy();
  });

  it('ignora falha de início de sessão que pertence à seleção anterior', async () => {
    const fixture = TestBed.createComponent(StudyPage), page = fixture.componentInstance;
    await fixture.whenStable();
    let fail!: (error: Error) => void;
    api.post.mockReturnValueOnce(new Promise((_, reject) => { fail = reject; }));
    const pending = page.start();
    TestBed.inject(Contests).choose('second'); await page.changeContest();
    fail(new Error('Nenhuma questão no primeiro concurso')); await pending;
    expect(page.error()).toBe(''); expect(page.session()).toBeNull(); fixture.destroy();
  });

  it.each(['unavailable', 'legacy', 'board'])('orienta a configuração e impede geração inválida (%s)', async reason => {
    const fixture = TestBed.createComponent(StudyPage), page = fixture.componentInstance;
    await fixture.whenStable();
    if (reason === 'unavailable') page.ai.set(false);
    else if (reason === 'legacy') { TestBed.inject(Contests).choose(''); await page.changeContest(); }
    else TestBed.inject(Contests).items.update(items => items.map(t => ({ ...t, board: '' })));
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('[data-action="generate-all"]').disabled).toBe(true);
    await page.generate(); expect(api.post).not.toHaveBeenCalled(); fixture.destroy();
  });

  it('mostra contagens dos modos de estudo, envia o modo escolhido e alerta quando o modo está vazio', async () => {
    const fixture = TestBed.createComponent(StudyPage), page = fixture.componentInstance;
    await fixture.whenStable(); fixture.detectChanges();
    const root: HTMLElement = fixture.nativeElement;
    expect(root.querySelector('[data-mode="Random"]')?.textContent).toContain('12');
    expect(root.querySelector('[data-mode="Unanswered"]')?.textContent).toContain('5');
    expect(root.querySelector('[data-mode="WrongAnswers"]')?.textContent).toContain('3');
    expect(root.querySelector('[data-mode="SpacedReview"]')?.textContent).toContain('4');

    root.querySelector<HTMLButtonElement>('[data-mode="WrongAnswers"]')!.click();
    fixture.detectChanges();
    expect(page.mode).toBe('WrongAnswers');

    // Mode with 0 questions shows preventive notice before starting
    page.modeSummary.set({ totalAvailable: 4, unanswered: 0, wrongAnswers: 0, dueForReview: 0 });
    fixture.detectChanges();
    expect(root.querySelector('.mode-empty-note')?.textContent).toContain('Nenhuma questão');

    page.modeSummary.set({ totalAvailable: 12, unanswered: 5, wrongAnswers: 3, dueForReview: 4 });
    fixture.detectChanges();
    expect(root.querySelector('.mode-empty-note')).toBeNull();

    api.post.mockResolvedValueOnce(sample());
    root.querySelector<HTMLButtonElement>('[data-action="start-study"]')!.click();
    await fixture.whenStable();
    expect(api.post).toHaveBeenLastCalledWith('/study/sessions', {
      topicIds: [], origin: 'AiGenerated', count: 10, contestId: 'first', mode: 'WrongAnswers',
    });
    fixture.destroy();
  });

  it('descarta resposta atrasada de /study/summary quando o filtro muda rapidamente', async () => {
    const fixture = TestBed.createComponent(StudyPage), page = fixture.componentInstance;
    await fixture.whenStable();
    let finishOld!: (value: unknown) => void;
    const previous = api.get.getMockImplementation()!;
    api.get.mockImplementationOnce(() => new Promise(resolve => { finishOld = resolve; }));
    const oldCall = page.refreshSummary();
    api.get.mockImplementation((url: string) =>
      url.startsWith('/study/summary') ? Promise.resolve({ totalAvailable: 9, unanswered: 9, wrongAnswers: 0, dueForReview: 0 }) : previous(url));
    page.selectTopic('matematica');
    await fixture.whenStable();
    finishOld({ totalAvailable: 99, unanswered: 99, wrongAnswers: 99, dueForReview: 99 });
    await oldCall;
    expect(page.modeSummary()?.totalAvailable).toBe(9);
    fixture.destroy();
  });
});

describe('Pré-seleção por query params na Hora de estudar', () => {
  const api = { get: vi.fn(), post: vi.fn() };
  const topics = [
    { id: 'portugues', name: 'Português', parentId: null, questionCount: 4 },
    { id: 'ortografia', name: 'Ortografia', parentId: 'portugues', questionCount: 2 },
  ];
  const setupWithQuery = async (query: Record<string, string>) => {
    vi.resetAllMocks(); localStorage.clear();
    api.get.mockImplementation((url: string) => Promise.resolve(
      url === '/notices' ? [{ id: 'first', title: 'Primeiro concurso', board: 'VUNESP', role: '' }] :
      url === '/topics?contestId=first' ? topics :
      url.startsWith('/study/summary') ? { totalAvailable: 4, unanswered: 2, wrongAnswers: 1, dueForReview: 2 } :
      url === '/capabilities' ? { ai: true } : []));
    await TestBed.configureTestingModule({
      imports: [StudyPage],
      providers: [
        provideRouter([]),
        { provide: ActivatedRoute, useValue: { paramMap: of(convertToParamMap({})), queryParamMap: of(convertToParamMap(query)) } },
        { provide: Api, useValue: api },
      ],
    }).compileComponents();
  };

  it('aplica topicId, mode e origin válidos da URL sem alterar o padrão quando ausentes', async () => {
    await setupWithQuery({ topicId: 'ortografia', mode: 'SpacedReview', origin: 'all' });
    const fixture = TestBed.createComponent(StudyPage), page = fixture.componentInstance;
    await fixture.whenStable(); fixture.detectChanges();
    expect(page.mode).toBe('SpacedReview');
    expect(page.origin).toBe('all');
    expect(page.selectedTopics).toEqual(['ortografia']);
    expect(api.get).toHaveBeenCalledWith(expect.stringContaining('/study/summary?contestId=first&topicIds=ortografia'));
    fixture.destroy();
  });

  it('ignora query params inválidos com fallback seguro (Review Focus #5)', async () => {
    await setupWithQuery({ topicId: 'inexistente', mode: 'Invalido', origin: 'Desconhecido' });
    const fixture = TestBed.createComponent(StudyPage), page = fixture.componentInstance;
    await fixture.whenStable(); fixture.detectChanges();
    expect(page.mode).toBe('Random');
    expect(page.origin).toBe('AiGenerated');
    expect(page.selectedTopics).toEqual([]);
    fixture.destroy();
  });

  it('reseta mode, origin e selectedTopics quando a rota /estudar é reutilizada com novos query params ou sem filtros', async () => {
    vi.resetAllMocks(); localStorage.clear();
    const query$ = new BehaviorSubject(convertToParamMap({ topicId: 'ortografia', mode: 'WrongAnswers', origin: 'PreviousExam' }));
    api.get.mockImplementation((url: string) => Promise.resolve(
      url === '/notices' ? [{ id: 'first', title: 'Primeiro concurso', board: 'VUNESP', role: '' }] :
      url === '/topics?contestId=first' ? topics :
      url.startsWith('/study/summary') ? { totalAvailable: 4, unanswered: 2, wrongAnswers: 1, dueForReview: 2 } :
      url === '/capabilities' ? { ai: true } : []));
    await TestBed.configureTestingModule({
      imports: [StudyPage],
      providers: [
        provideRouter([]),
        { provide: ActivatedRoute, useValue: { paramMap: of(convertToParamMap({})), queryParamMap: query$.asObservable() } },
        { provide: Api, useValue: api },
      ],
    }).compileComponents();

    const fixture = TestBed.createComponent(StudyPage), page = fixture.componentInstance;
    await fixture.whenStable(); fixture.detectChanges();
    expect(page.mode).toBe('WrongAnswers');
    expect(page.origin).toBe('PreviousExam');
    expect(page.selectedTopics).toEqual(['ortografia']);

    // Navigate to another shortcut without topicId -> clears selectedTopics
    query$.next(convertToParamMap({ mode: 'Unanswered', origin: 'all' }));
    await fixture.whenStable();
    expect(page.mode).toBe('Unanswered');
    expect(page.origin).toBe('all');
    expect(page.selectedTopics).toEqual([]);

    // Navigate back to plain /estudar -> resets to defaults (Random, AiGenerated, [])
    query$.next(convertToParamMap({}));
    await fixture.whenStable();
    expect(page.mode).toBe('Random');
    expect(page.origin).toBe('AiGenerated');
    expect(page.selectedTopics).toEqual([]);
    fixture.destroy();
  });
});
describe('Feedback da sessão de estudo', () => {
  const api = { get: vi.fn(), post: vi.fn() };
  beforeEach(async () => {
    vi.resetAllMocks();
    api.get.mockImplementation((url: string) =>
      Promise.resolve(
        url === '/topics' ? [] : { ai: false, ocr: false, automaticExamImport: false },
      ),
    );
    await TestBed.configureTestingModule({
      imports: [StudyPage],
      providers: [
        provideRouter([]),
        { provide: ActivatedRoute, useValue: { paramMap: of(convertToParamMap({})) } },
        { provide: Api, useValue: api },
      ],
    }).compileComponents();
  });
  it('aguarda a confirmação do servidor antes de mostrar o resultado', async () => {
    const fixture = TestBed.createComponent(StudyPage),
      component = fixture.componentInstance;
    component.session.set(sample());
    let finish!: (value: unknown) => void;
    api.post.mockReturnValue(
      new Promise((resolve) => {
        finish = resolve;
      }),
    );
    const pending = component.answer('b');
    expect(component.busy()).toBe(true);
    expect(component.active()?.selectedAlternativeId).toBeNull();
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).not.toContain('Você acertou!');
    finish({
      ...sample().items[0],
      selectedAlternativeId: 'b',
      correctAlternativeId: 'b',
      isCorrect: true,
      answeredAt: '2026-10-20T06:01:00Z',
      preparedExplanation: 'Dois mais dois é quatro, pois somamos duas unidades a duas.',
    });
    await pending;
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('Você acertou!');
    expect(component.answered()).toBe(1);
    expect(fixture.nativeElement.textContent).toContain('Dois mais dois é quatro');
    expect(api.post).toHaveBeenCalledTimes(1);
  });
  it('mantém a tentativa aberta quando o salvamento falha', async () => {
    const fixture = TestBed.createComponent(StudyPage),
      component = fixture.componentInstance;
    component.session.set(sample());
    api.post.mockRejectedValue(new ApiError('Banco indisponível', 503));
    await component.answer('b');
    fixture.detectChanges();
    expect(component.active()?.selectedAlternativeId).toBeNull();
    expect(component.answered()).toBe(0);
    expect(component.error()).toBe('Banco indisponível');
    expect(component.busy()).toBe(false);
    expect(fixture.nativeElement.textContent).not.toContain('Você acertou!');
  });
  it.each([true, false])('mostra a explicação pronta após a resposta, mesmo sem IA disponível (acerto: %s)', async (correct) => {
    const fixture = TestBed.createComponent(StudyPage), component = fixture.componentInstance;
    const session = sample();
    session.items[0] = { ...session.items[0], selectedAlternativeId: correct ? 'b' : 'a',
      correctAlternativeId: 'b', isCorrect: correct, preparedExplanation: 'Explicação pronta da versão respondida.' };
    component.session.set(session);
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain(correct ? 'Você acertou!' : 'Você errou.');
    expect(fixture.nativeElement.textContent).toContain('Explicação pronta da versão respondida.');
    expect(api.post).not.toHaveBeenCalled();
  });
  it('oculta explicações na interface enquanto a tentativa não foi respondida', () => {
    const fixture = TestBed.createComponent(StudyPage), session = sample();
    session.items[0].preparedExplanation = 'Conteúdo que não deve aparecer antes da resposta.';
    session.items[0].explanation = 'Explicação extra também oculta.';
    fixture.componentInstance.session.set(session);
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).not.toContain('Conteúdo que não deve aparecer');
    expect(fixture.nativeElement.textContent).not.toContain('Explicação extra também oculta');
  });
  it('mantém a explicação pronta e o botão ativo para pedir outras explicações ou repetir uma falha', async () => {
    const fixture = TestBed.createComponent(StudyPage), component = fixture.componentInstance;
    await fixture.whenStable();
    const session = sample();
    session.items[0] = { ...session.items[0], selectedAlternativeId: 'a', correctAlternativeId: 'b',
      isCorrect: false, preparedExplanation: 'Explicação pronta preservada.' };
    component.session.set(session);
    component.ai.set(true);
    fixture.detectChanges();
    const button = () => Array.from<HTMLButtonElement>(fixture.nativeElement.querySelectorAll('button'))
      .find(b => b.textContent?.includes('Explicar com IA') || b.textContent?.includes('Preparando explicação'))!;
    expect(button().disabled).toBe(false);
    let finish!: (value: { explanation: string }) => void;
    api.post.mockReturnValueOnce(new Promise(resolve => finish = resolve));
    button().click();
    fixture.detectChanges();
    expect(button().disabled).toBe(true);
    expect(button().getAttribute('aria-busy')).toBe('true');
    finish({ explanation: 'Outra abordagem da IA.' });
    await fixture.whenStable();
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('Outra abordagem da IA.');
    expect(fixture.nativeElement.textContent).toContain('Explicação pronta preservada.');
    expect(button().disabled).toBe(false);
    api.post.mockRejectedValueOnce(new ApiError('Falha na explicação extra', 503));
    await component.explain();
    fixture.detectChanges();
    expect(api.post).toHaveBeenLastCalledWith('/study/sessions/session/items/item/explanation?regenerate=true');
    expect(fixture.nativeElement.textContent).toContain('Falha na explicação extra');
    expect(fixture.nativeElement.textContent).toContain('Explicação pronta preservada.');
    expect(fixture.nativeElement.textContent).toContain('Outra abordagem da IA.');
    expect(button().disabled).toBe(false);
  });
});
