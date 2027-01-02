import { TestBed } from '@angular/core/testing';
import { NgForm } from '@angular/forms';
import { provideRouter } from '@angular/router';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { Api, Auth } from '../core/api';
import { Contests } from '../core/contests';
import { QuestionsPage } from './questions';
describe('Questões por concurso', () => {
  const api = { get: vi.fn(), post: vi.fn(), put: vi.fn(), delete: vi.fn() };
  beforeEach(async () => {
    vi.resetAllMocks(); localStorage.clear();
    api.get.mockImplementation((url: string) => Promise.resolve(
      url === '/notices' ? [{ id: 'one', title: 'Concurso um', board: 'Banca um' }, { id: 'two', title: 'Concurso dois', board: 'Banca dois' }] :
      url === '/capabilities' ? { ai: true } : url.startsWith('/topics') ? [{ id: url.includes('two') ? 't2' : 't1', name: 'Tema' }] :
      url.startsWith('/questions/summary') ? { total: 3, available: 2, inReview: 1, previousExam: 1, aiGenerated: 2, boards: ['FGV', 'VUNESP'] } :
      url.startsWith('/questions') ? { items: [], total: 0, page: 1 } : []));
    api.post.mockResolvedValue({ id: 'job' });
    api.put.mockResolvedValue({});
    api.delete.mockResolvedValue(undefined);
    await TestBed.configureTestingModule({ imports: [QuestionsPage], providers: [provideRouter([]), { provide: Api, useValue: api }] }).compileComponents();
  });
  it('envia concurso e quantidade por tema ao gerar para todos, com total visível', async () => {
    const fixture = TestBed.createComponent(QuestionsPage), page = fixture.componentInstance;
    await fixture.whenStable(); page.select('generate'); page.allTopics = true; page.count = 2;
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('1 temas × 2');
    await page.submit({ invalid: false } as NgForm);
    expect(api.post).toHaveBeenCalledWith('/questions/generate', expect.objectContaining({ contestId: 'one', allTopics: true, count: 2 }));
    fixture.destroy();
  });
  it.each([false, true])('oferece vinte questões no banco para um tema ou todos (%s)', async allTopics => {
    const fixture = TestBed.createComponent(QuestionsPage), page = fixture.componentInstance;
    await fixture.whenStable(); page.select('generate'); page.allTopics = allTopics; page.topicId = allTopics ? '' : 't1';
    fixture.detectChanges(); await fixture.whenStable(); fixture.detectChanges();
    const root: HTMLElement = fixture.nativeElement;
    const quantity = root.querySelector<HTMLSelectElement>('[name="count"]')!;
    expect(quantity.options).toHaveLength(20);
    quantity.value = quantity.options[19].value; quantity.dispatchEvent(new Event('change'));
    await fixture.whenStable(); fixture.detectChanges();
    root.querySelector<HTMLButtonElement>('form button.primary')!.click(); await fixture.whenStable();
    expect(api.post).toHaveBeenCalledWith('/questions/generate', expect.objectContaining({ count: 20, allTopics, contestId: 'one' }));
    fixture.destroy();
  });
  it('trocar de concurso limpa o tema anterior e busca somente as questões do escolhido', async () => {
    const fixture = TestBed.createComponent(QuestionsPage), page = fixture.componentInstance;
    await fixture.whenStable(); page.topicId = 't1'; page.allTopics = true; page.researchBoard = 'VUNESP';
    TestBed.inject(Contests).choose('two'); await page.changeContest();
    expect(page.topicId).toBe(''); expect(page.allTopics).toBe(false); expect(page.board).toBe('Banca dois'); expect(page.researchBoard).toBe('');
    expect(page.topics()[0].id).toBe('t2');
    expect(api.get).toHaveBeenCalledWith('/questions?page=1&contestId=two');
    fixture.destroy();
  });
  it('busca para todos os temas com mínimo de dez e mostra o total sem exigir um tema individual', async () => {
    const fixture = TestBed.createComponent(QuestionsPage), page = fixture.componentInstance;
    await fixture.whenStable(); page.select('research'); page.allTopics = true;
    fixture.detectChanges(); await fixture.whenStable(); fixture.detectChanges();
    const root: HTMLElement = fixture.nativeElement;
    expect(root.textContent).toContain('Buscar questões relacionadas ao tema');
    expect(root.textContent).not.toContain('Buscar provas');
    expect(root.querySelector('.search-summary')?.textContent).toContain('10questões como meta');
    expect(root.querySelector<HTMLSelectElement>('[name="topicId"]')!.disabled).toBe(true);
    const quantity = root.querySelector<HTMLSelectElement>('[name="researchCount"]')!;
    expect(Array.from(quantity.options).every(option => Number(option.textContent?.split(' ')[0]) >= 10)).toBe(true);
    const button = root.querySelector<HTMLButtonElement>('form button.primary')!;
    expect(button.disabled).toBe(false); button.click(); await fixture.whenStable();
    expect(api.post).toHaveBeenCalledWith('/questions/research', expect.objectContaining({
      topicId: '00000000-0000-0000-0000-000000000000', contestId: 'one', allTopics: true, count: 10,
    }));
    expect(page.success()).toContain('10 questões por tema'); fixture.destroy();
  });
  it('mantém as quantidades independentes ao trocar entre gerar e buscar e exige um tema na busca individual', async () => {
    const fixture = TestBed.createComponent(QuestionsPage), page = fixture.componentInstance;
    await fixture.whenStable(); page.select('generate'); page.count = 3; page.select('research');
    fixture.detectChanges(); await fixture.whenStable(); fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('form button.primary').disabled).toBe(true);
    const theme = fixture.nativeElement.querySelector('[name="topicId"]') as HTMLSelectElement;
    theme.value = 't1'; theme.dispatchEvent(new Event('change'));
    const quantity = fixture.nativeElement.querySelector('[name="researchCount"]') as HTMLSelectElement;
    quantity.value = Array.from(quantity.options).find(option => option.textContent?.trim() === '20 questões')!.value;
    quantity.dispatchEvent(new Event('change')); await fixture.whenStable(); fixture.detectChanges();
    fixture.nativeElement.querySelector('form button.primary').click(); await fixture.whenStable();
    expect(api.post).toHaveBeenCalledWith('/questions/research', expect.objectContaining({ topicId: 't1', allTopics: false, count: 20 }));
    page.select('generate'); expect(page.count).toBe(3); expect(page.researchCount).toBe(20); fixture.destroy();
  });
  it('só confirma a busca depois da resposta e evita reenvio enquanto aguarda o servidor', async () => {
    const fixture = TestBed.createComponent(QuestionsPage), page = fixture.componentInstance;
    await fixture.whenStable(); page.select('research'); page.allTopics = true;
    let reject!: (reason: Error) => void;
    api.post.mockReturnValueOnce(new Promise((_, fail) => { reject = fail; }));
    const pending = page.submit({ invalid: false } as NgForm); fixture.detectChanges();
    expect(page.busy()).toBe(true); expect(page.success()).toBe('');
    await page.submit({ invalid: false } as NgForm); expect(api.post).toHaveBeenCalledTimes(1);
    reject(new Error('Falha ao agendar')); await pending;
    expect(page.busy()).toBe(false); expect(page.success()).toBe(''); expect(page.error()).toBe('Falha ao agendar'); fixture.destroy();
  });
  it.each([false, true])('envia o filtro VUNESP na busca individual/em lote (%s) e preserva a banca de geração', async (allTopics) => {
    const fixture = TestBed.createComponent(QuestionsPage), page = fixture.componentInstance;
    await fixture.whenStable(); page.select('research'); page.allTopics = allTopics; page.topicId = allTopics ? '' : 't1';
    fixture.detectChanges(); await fixture.whenStable(); fixture.detectChanges();
    const root: HTMLElement = fixture.nativeElement;
    const filter = root.querySelector<HTMLInputElement>('[name="boardFilter"]')!;
    expect(filter.readOnly).toBe(false); expect(filter.placeholder).toBe('Banca um');
    expect(root.querySelector('datalist option[value="VUNESP"]')).not.toBeNull();
    filter.value = 'VUNESP'; filter.dispatchEvent(new Event('input')); await fixture.whenStable(); fixture.detectChanges();
    expect(root.querySelector('.search-summary')?.textContent).toContain('VUNESP');
    expect(root.textContent).toContain('gabarito oficial verificados');
    root.querySelector<HTMLButtonElement>('form button.primary')!.click(); await fixture.whenStable();
    expect(api.post).toHaveBeenCalledWith('/questions/research', expect.objectContaining({ boardFilter: 'VUNESP', allTopics, count: 10 }));
    expect(page.success()).toContain('somente para a banca VUNESP');
    page.select('generate'); fixture.detectChanges(); await fixture.whenStable(); fixture.detectChanges();
    expect(page.board).toBe('Banca um'); expect(root.querySelector<HTMLInputElement>('[name="board"]')!.readOnly).toBe(true);
    fixture.destroy();
  });
  it('limpa a seleção e os concursos ao trocar de usuário', async () => {
    const fixture = TestBed.createComponent(QuestionsPage);
    await fixture.whenStable();
    const contests = TestBed.inject(Contests);
    expect(contests.id()).toBe('one');
    TestBed.inject(Auth).user.set({ id: 'another-user', displayName: 'Outra pessoa', email: 'fixture@example.invalid' });
    fixture.detectChanges(); await fixture.whenStable();
    expect(contests.id()).toBe(''); expect(contests.items()).toEqual([]);
    fixture.destroy();
  });

  it('carrega resumo do banco, filtra por status com aria-pressed, texto, tema, origem e banca e limpa filtros', async () => {
    const fixture = TestBed.createComponent(QuestionsPage), page = fixture.componentInstance;
    await fixture.whenStable(); fixture.detectChanges();
    const root: HTMLElement = fixture.nativeElement;

    expect(api.get).toHaveBeenCalledWith('/questions/summary?contestId=one');
    const reviewBtn = root.querySelector<HTMLButtonElement>('[data-status-filter="review"]')!;
    const allBtn = root.querySelector<HTMLButtonElement>('[data-status-filter="all"]')!;
    expect(allBtn.getAttribute('aria-pressed')).toBe('true');
    expect(reviewBtn.getAttribute('aria-pressed')).toBe('false');
    expect(reviewBtn.textContent).toContain('1');

    reviewBtn.click();
    await fixture.whenStable(); fixture.detectChanges();
    expect(reviewBtn.getAttribute('aria-pressed')).toBe('true');
    expect(api.get).toHaveBeenCalledWith('/questions?page=1&contestId=one&status=review');

    page.filterQuery = 'licitação';
    page.filterTopicId = 't1';
    page.filterOrigin = 'PreviousExam';
    page.filterBoard = 'VUNESP';
    await page.applyFilters();
    expect(api.get).toHaveBeenLastCalledWith('/questions?page=1&contestId=one&q=licita%C3%A7%C3%A3o&topicId=t1&origin=PreviousExam&board=VUNESP&status=review');

    await page.clearFilters();
    expect(page.filterStatus()).toBe('all');
    expect(page.filterQuery).toBe('');
    expect(page.filterTopicId).toBe('');
    expect(page.filterOrigin).toBe('all');
    expect(page.filterBoard).toBe('');
    expect(api.get).toHaveBeenLastCalledWith('/questions?page=1&contestId=one');
    fixture.destroy();
  });

  it('descarta respostas atrasadas de /questions e alterna disponibilidade para IA abrindo revisão para concurso anterior', async () => {
    const aiQuestion = {
      id: 'q-ai', contestId: 'one', statement: 'Questão IA v2 reportada.', origin: 'AiGenerated' as const,
      board: 'VUNESP', exam: 'Exame', year: 2026, sourceUrl: null, available: false, topicIds: ['t1'],
      version: 2, reportCount: 2,
    };
    const prevQuestion = {
      id: 'q-prev', contestId: 'one', statement: 'Questão anterior em revisão.', origin: 'PreviousExam' as const,
      board: 'FGV', exam: 'Exame', year: 2025, sourceUrl: 'https://fgv.br/p1', available: false, topicIds: ['t1'],
      version: 1, reportCount: 1,
    };
    api.get.mockImplementation((url: string) => Promise.resolve(
      url === '/notices' ? [{ id: 'one', title: 'Concurso um', board: 'Banca um' }, { id: 'two', title: 'Concurso dois', board: 'Banca dois' }] :
      url === '/capabilities' ? { ai: true } :
      url.startsWith('/topics') ? [{ id: 't1', name: 'Tema' }] :
      url.startsWith('/questions/summary') ? { total: 2, available: 0, inReview: 2, previousExam: 1, aiGenerated: 1, boards: ['FGV', 'VUNESP'] } :
      url === '/questions/q-prev' ? {
        ...prevQuestion, alternatives: [{ id: 'a', position: 0, text: 'A' }, { id: 'b', position: 1, text: 'B' }],
        correctIndex: 0, correctAlternativeId: 'a', role: '', answerSourceUrl: null, sourceReference: 'Q1',
        model: null, rationale: null, createdAt: '2026-12-01T10:00:00Z', reports: [{ id: 'r1', reason: 'Conferir', createdAt: '2026-12-02T10:00:00Z' }],
      } :
      url.startsWith('/questions') ? { items: [aiQuestion, prevQuestion], total: 2, page: 1 } : []));

    const fixture = TestBed.createComponent(QuestionsPage), page = fixture.componentInstance;
    await fixture.whenStable(); fixture.detectChanges();
    const root: HTMLElement = fixture.nativeElement;
    expect(root.textContent).toContain('v2');
    expect(root.textContent).toContain('2 relatos');

    // Quick reactivate on AiGenerated posts /availability
    api.post.mockResolvedValueOnce({ ...aiQuestion, available: true });
    await page.toggleAvailability(aiQuestion);
    expect(api.post).toHaveBeenCalledWith('/questions/q-ai/availability', { available: true });

    // Reactivate on PreviousExam in review does NOT post /availability directly — opens review panel pre-armed for reactivation (Review Focus #5)
    api.post.mockClear();
    await page.toggleAvailability(prevQuestion);
    await fixture.whenStable();
    fixture.detectChanges();
    expect(api.post).not.toHaveBeenCalled();
    expect(api.get).toHaveBeenCalledWith('/questions/q-prev');
    expect(page.editAvailable).toBe(true);
    expect(page.needsOfficialConfirmation()).toBe(true);
    expect(root.querySelector('[name="editOfficialConfirmed"]')).not.toBeNull();
    expect(root.querySelector('[data-action="save-edit"]')?.textContent).toContain('Salvar e reativar');

    // Stale list response guard on contest change
    let resolveStale!: (value: unknown) => void;
    api.get.mockImplementationOnce(() => new Promise(r => { resolveStale = r; }));
    const staleLoad = page.load(1);
    TestBed.inject(Contests).choose('two');
    await page.changeContest();
    resolveStale({ items: [aiQuestion], total: 99, page: 1 });
    await staleLoad;
    expect(page.questions()?.total).not.toBe(99);
    fixture.destroy();
  });

  it('abre painel Revisar/Editar para questão IA com relatos, rastreabilidade somente-leitura e salva via PUT', async () => {
    const aiDetail = {
      id: 'q-ai-1', contestId: 'one', version: 1, available: false, origin: 'AiGenerated' as const,
      statement: 'Enunciado IA original com problema.',
      alternatives: [
        { id: 'a1', position: 0, text: 'Opção A' },
        { id: 'a2', position: 1, text: 'Opção B' },
        { id: 'a3', position: 2, text: 'Opção C' },
      ],
      correctIndex: 1, correctAlternativeId: 'a2', topicIds: ['t1'],
      board: 'VUNESP', exam: 'Concurso Um', role: 'Analista', year: 2026,
      sourceUrl: null, answerSourceUrl: null, sourceReference: 'prompt:questions-v5-batch-review',
      model: 'gpt-test', rationale: 'Explicação inicial.', createdAt: '2026-12-01T10:00:00Z',
      reports: [{ id: 'r1', reason: 'Alternativa B ambígua.', createdAt: '2026-12-10T14:30:00Z' }],
    };
    api.get.mockImplementation((url: string) => Promise.resolve(
      url === '/notices' ? [{ id: 'one', title: 'Concurso um', board: 'Banca um' }] :
      url === '/capabilities' ? { ai: true } :
      url.startsWith('/topics') ? [{ id: 't1', name: 'Tema' }] :
      url.startsWith('/questions/summary') ? { total: 1, available: 0, inReview: 1, previousExam: 0, aiGenerated: 1, boards: ['VUNESP'] } :
      url === '/questions/q-ai-1' ? aiDetail :
      url.startsWith('/questions') ? { items: [{ ...aiDetail, reportCount: 1 }], total: 1, page: 1 } : []));
    api.put.mockResolvedValue({ ...aiDetail, version: 2, available: true });

    const fixture = TestBed.createComponent(QuestionsPage), page = fixture.componentInstance;
    await fixture.whenStable(); fixture.detectChanges();
    const root: HTMLElement = fixture.nativeElement;

    root.querySelector<HTMLButtonElement>('[data-action="edit-question"]')!.click();
    await fixture.whenStable(); fixture.detectChanges();

    const editor = root.querySelector('.question-editor')!;
    expect(editor).not.toBeNull();
    expect(editor.textContent).toContain('Alternativa B ambígua.');
    expect(editor.textContent).toContain('gpt-test');
    expect(editor.textContent).toContain('prompt:questions-v5-batch-review');
    // AiGenerated does NOT render editable sourceUrl/sourceReference or official confirmation
    expect(editor.querySelector('[name="editSourceUrl"]')).toBeNull();
    expect(editor.querySelector('[name="editOfficialConfirmed"]')).toBeNull();

    page.editStatement = 'Enunciado IA corrigido e claro.';
    page.editAvailable = true;
    await page.saveEdit({ invalid: false } as NgForm);
    fixture.detectChanges();

    expect(api.put).toHaveBeenCalledWith('/questions/q-ai-1', expect.objectContaining({
      statement: 'Enunciado IA corrigido e claro.',
      available: true,
      officialAnswerConfirmed: false,
      topicIds: ['t1'],
    }));
    expect(page.editing()).toBeNull();
    expect(page.success()).toContain('atualizada');
    fixture.destroy();
  });

  it('exige confirmação de gabarito oficial em concurso anterior, executa exclusão em 2 passos e descarta detalhe atrasado', async () => {
    const prevDetail = {
      id: 'q-prev-1', contestId: 'one', version: 1, available: false, origin: 'PreviousExam' as const,
      statement: 'Enunciado oficial de concurso anterior.',
      alternatives: [
        { id: 'a1', position: 0, text: 'Opção A' },
        { id: 'a2', position: 1, text: 'Opção B' },
      ],
      correctIndex: 0, correctAlternativeId: 'a1', topicIds: ['t1'],
      board: 'FGV', exam: 'Tribunal', role: 'Analista', year: 2025,
      sourceUrl: 'https://conhecimento.fgv.br/prova', answerSourceUrl: null, sourceReference: 'Caderno 1 Q5',
      model: null, rationale: null, createdAt: '2026-12-01T10:00:00Z',
      reports: [{ id: 'r1', reason: 'Gabarito alterado após recurso.', createdAt: '2026-12-12T09:00:00Z' }],
    };
    api.get.mockImplementation((url: string) => Promise.resolve(
      url === '/notices' ? [{ id: 'one', title: 'Concurso um', board: 'Banca um' }, { id: 'two', title: 'Concurso dois', board: 'Banca dois' }] :
      url === '/capabilities' ? { ai: true } :
      url.startsWith('/topics') ? [{ id: 't1', name: 'Tema' }] :
      url.startsWith('/questions/summary') ? { total: 1, available: 0, inReview: 1, previousExam: 1, aiGenerated: 0, boards: ['FGV'] } :
      url === '/questions/q-prev-1' ? prevDetail :
      url.startsWith('/questions') ? { items: [{ ...prevDetail, reportCount: 1 }], total: 1, page: 1 } : []));
    api.put.mockResolvedValue({ ...prevDetail, available: true, version: 2 });

    const fixture = TestBed.createComponent(QuestionsPage), page = fixture.componentInstance;
    await fixture.whenStable(); fixture.detectChanges();

    await page.openEditor('q-prev-1');
    await fixture.whenStable();
    fixture.detectChanges();
    const editor = fixture.nativeElement.querySelector('.question-editor') as HTMLElement;
    expect(editor.querySelector('[name="editSourceUrl"]')).not.toBeNull();
    expect(editor.querySelector('[name="editSourceReference"]')).not.toBeNull();

    // Toggling available checkbox triggers needsOfficialConfirmation()
    const availableBox = editor.querySelector<HTMLInputElement>('[name="editAvailable"]')!;
    availableBox.click();
    await fixture.whenStable();
    fixture.detectChanges();
    expect(page.editAvailable).toBe(true);
    expect(page.needsOfficialConfirmation()).toBe(true);
    expect(editor.querySelector('[name="editOfficialConfirmed"]')).not.toBeNull();

    // Two-step delete: request -> cancel does NOT call delete; request -> confirm calls DELETE
    editor.querySelector<HTMLButtonElement>('[data-action="request-delete"]')!.click();
    fixture.detectChanges();
    expect(editor.textContent).toContain('histórico de tentativas');
    editor.querySelector<HTMLButtonElement>('[data-action="cancel-delete"]')!.click();
    fixture.detectChanges();
    expect(api.delete).not.toHaveBeenCalled();

    editor.querySelector<HTMLButtonElement>('[data-action="request-delete"]')!.click();
    fixture.detectChanges();
    editor.querySelector<HTMLButtonElement>('[data-action="confirm-delete"]')!.click();
    await fixture.whenStable(); fixture.detectChanges();
    expect(api.delete).toHaveBeenCalledWith('/questions/q-prev-1');
    expect(page.editing()).toBeNull();

    // Stale detail guard (Review Focus #5): slow openEditor discarded after contest change
    let resolveDetail!: (value: unknown) => void;
    api.get.mockImplementationOnce(() => new Promise(r => { resolveDetail = r; }));
    const slowOpen = page.openEditor('q-prev-1');
    TestBed.inject(Contests).choose('two');
    await page.changeContest();
    resolveDetail(prevDetail);
    await slowOpen;
    expect(page.editing()).toBeNull();
    fixture.destroy();
  });

  it('move o foco acessível para o painel de edição ao abrir e protege tópicos e salvamento contra trocas rápidas de concurso', async () => {
    const aiDetail = {
      id: 'q-focus', contestId: 'one', version: 1, available: true, origin: 'AiGenerated' as const,
      statement: 'Questão para testar foco acessível e corrida de estado.',
      alternatives: [{ id: 'a1', position: 0, text: 'Opção A' }, { id: 'a2', position: 1, text: 'Opção B' }],
      correctIndex: 0, correctAlternativeId: 'a1', topicIds: ['t1'],
      board: 'VUNESP', exam: 'Concurso Um', role: '', year: 2026,
      sourceUrl: null, answerSourceUrl: null, sourceReference: 'prompt:focus',
      model: 'gpt-test', rationale: 'Explicação.', createdAt: '2026-12-01T10:00:00Z',
      reports: [],
    };
    api.get.mockImplementation((url: string) => Promise.resolve(
      url === '/notices' ? [{ id: 'one', title: 'Concurso um', board: 'Banca um' }, { id: 'two', title: 'Concurso dois', board: 'Banca dois' }] :
      url === '/capabilities' ? { ai: true } :
      url.startsWith('/topics?contestId=one') ? [{ id: 't1', name: 'Tema Um' }] :
      url.startsWith('/topics?contestId=two') ? [{ id: 't2', name: 'Tema Dois' }] :
      url.startsWith('/questions/summary') ? { total: 1, available: 1, inReview: 0, previousExam: 0, aiGenerated: 1, boards: ['VUNESP'] } :
      url === '/questions/q-focus' ? aiDetail :
      url.startsWith('/questions') ? { items: [{ ...aiDetail, reportCount: 0 }], total: 1, page: 1 } : []));

    const fixture = TestBed.createComponent(QuestionsPage), page = fixture.componentInstance;
    await fixture.whenStable(); fixture.detectChanges();
    const root: HTMLElement = fixture.nativeElement;

    await page.openEditor('q-focus');
    await fixture.whenStable(); fixture.detectChanges();
    const editor = root.querySelector<HTMLElement>('.question-editor')!;
    expect(editor.getAttribute('tabindex')).toBe('-1');
    expect(document.activeElement).toBe(editor);

    // While saveEdit is pending, list edit/toggle buttons are disabled and contest change discards stale toast
    let resolveSave!: (value: unknown) => void;
    api.put.mockReturnValueOnce(new Promise(r => { resolveSave = r; }));
    const pendingSave = page.saveEdit({ invalid: false } as NgForm);
    fixture.detectChanges();
    expect(root.querySelector<HTMLButtonElement>('[data-action="edit-question"]')!.disabled).toBe(true);
    expect(root.querySelector<HTMLButtonElement>('[data-action="toggle-availability"]')!.disabled).toBe(true);

    // Switch contest while save is pending + verify stale /topics response is discarded
    let resolveSlowTopics!: (value: unknown) => void;
    const prevImpl = api.get.getMockImplementation()!;
    api.get.mockImplementation((url: string) =>
      url === '/topics?contestId=two' ? new Promise(r => { resolveSlowTopics = r; }) : prevImpl(url));
    TestBed.inject(Contests).choose('two');
    const slowContest = page.changeContest();
    TestBed.inject(Contests).choose('one');
    await page.changeContest();
    resolveSlowTopics([{ id: 't2', name: 'Tema Dois Atrasado' }]);
    await slowContest;
    expect(page.topics().map(t => t.id)).toEqual(['t1']);

    resolveSave({ ...aiDetail, version: 2 });
    await pendingSave;
    expect(page.success()).toBe('');
    fixture.destroy();
  });

  it('permite importar prova em PDF via FormData, valida arquivo no cliente, evita reenvio e descarta confirmação ao trocar concurso', async () => {
    const fixture = TestBed.createComponent(QuestionsPage), page = fixture.componentInstance;
    await fixture.whenStable(); fixture.detectChanges();
    const root: HTMLElement = fixture.nativeElement;

    const pdfTabBtn = Array.from(root.querySelectorAll<HTMLButtonElement>('.tab-buttons button'))
      .find(b => b.textContent?.includes('Importar prova (PDF)'))!;
    expect(pdfTabBtn).toBeDefined();
    pdfTabBtn.click();
    await fixture.whenStable(); fixture.detectChanges();

    // Client-side validation rejects non-PDF and > 15 MB files before sending
    const badFile = new File(['abc'], 'prova.docx', { type: 'application/vnd.openxmlformats-officedocument.wordprocessingml.document' });
    page.onPdfFileSelected('exam', { target: { files: [badFile], value: 'prova.docx' } } as unknown as Event);
    expect(page.pdfFileError()).toContain('.pdf');
    expect(page.pdfExamFile).toBeNull();

    const bigFile = new File(['%PDF-1.4'], 'enorme.pdf', { type: 'application/pdf' });
    Object.defineProperty(bigFile, 'size', { value: 16 * 1024 * 1024 });
    page.onPdfFileSelected('exam', { target: { files: [bigFile], value: 'enorme.pdf' } } as unknown as Event);
    expect(page.pdfFileError()).toContain('15 MB');
    expect(page.pdfExamFile).toBeNull();

    // Valid files + auto-classify mode (no topicId sent)
    const examPdf = new File(['%PDF-1.4 exam'], 'prova-gcm.pdf', { type: 'application/pdf' });
    const answerPdf = new File(['%PDF-1.4 key'], 'gabarito-gcm.pdf', { type: 'application/pdf' });
    page.onPdfFileSelected('exam', { target: { files: [examPdf] } } as unknown as Event);
    page.onPdfFileSelected('answer', { target: { files: [answerPdf] } } as unknown as Event);
    expect(page.pdfFileError()).toBe('');

    page.pdfBoard = 'VUNESP';
    page.pdfExam = 'Prova GCM 2025';
    page.pdfRole = 'Guarda Civil Municipal';
    page.pdfYear = 2025;
    page.pdfConfirmed = true;
    fixture.detectChanges();

    let finishUpload!: (value: unknown) => void;
    api.post.mockReturnValueOnce(new Promise(resolve => { finishUpload = resolve; }));
    const pendingUpload = page.submitPdfImport({ invalid: false } as NgForm);
    fixture.detectChanges();
    expect(page.busy()).toBe(true);
    // Duplicate submission blocked while busy
    await page.submitPdfImport({ invalid: false } as NgForm);
    expect(api.post).toHaveBeenCalledTimes(1);

    const [url, body] = api.post.mock.calls[0];
    expect(url).toBe('/questions/import-pdf');
    expect(body).toBeInstanceOf(FormData);
    const fd = body as FormData;
    expect(fd.get('contestId')).toBe('one');
    expect(fd.get('topicId')).toBeNull();
    expect(fd.get('board')).toBe('VUNESP');
    expect(fd.get('exam')).toBe('Prova GCM 2025');
    expect(fd.get('role')).toBe('Guarda Civil Municipal');
    expect(fd.get('year')).toBe('2025');
    expect(fd.get('officialAnswerConfirmed')).toBe('true');
    expect(fd.get('examFile')).toBe(examPdf);
    expect(fd.get('answerKeyFile')).toBe(answerPdf);

    finishUpload({ id: 'pdf-job-1', kind: 'ImportExamPdf', status: 'Queued' });
    await pendingUpload;
    expect(page.busy()).toBe(false);
    expect(page.success()).toContain('Importação de prova iniciada');
    expect(page.pdfExamFile).toBeNull();

    // Fixed topic mode + single PDF (no answerKeyFile) + stale confirmation discarded when contest changes
    page.pdfAutoClassify = false;
    page.pdfTopicId = 't1';
    page.onPdfFileSelected('exam', { target: { files: [examPdf] } } as unknown as Event);
    page.pdfBoard = 'VUNESP';
    page.pdfExam = 'Prova Única 2025';
    page.pdfYear = 2025;
    page.pdfSourceUrl = 'https://www.vunesp.com.br/prova.pdf';
    page.pdfConfirmed = true;
    let finishSecond!: (value: unknown) => void;
    api.post.mockReturnValueOnce(new Promise(resolve => { finishSecond = resolve; }));
    const secondUpload = page.submitPdfImport({ invalid: false } as NgForm);
    const [, secondBody] = api.post.mock.calls[1];
    expect((secondBody as FormData).get('topicId')).toBe('t1');
    expect((secondBody as FormData).get('answerKeyFile')).toBeNull();

    TestBed.inject(Contests).choose('two');
    await page.changeContest();
    // Important #4: switching contests clears previous contest's PDF metadata
    expect(page.pdfExam).toBe('');
    expect(page.pdfYear).toBeNull();
    expect(page.pdfSourceUrl).toBe('');
    expect(page.pdfAutoClassify).toBe(true);
    finishSecond({ id: 'pdf-job-2', kind: 'ImportExamPdf', status: 'Queued' });
    await secondUpload;
    expect(page.success()).toBe('');
    fixture.destroy();
  });

  it('permite editar e reativar questão PreviousExam importada de PDF sem sourceUrl no painel do Bloco 2', async () => {
    const pdfDetail = {
      id: 'q-pdf-1', contestId: 'one', version: 1, available: false, origin: 'PreviousExam' as const,
      statement: 'Enunciado importado de PDF sem link web oficial.',
      alternatives: [
        { id: 'a1', position: 0, text: 'Opção A' },
        { id: 'a2', position: 1, text: 'Opção B' },
      ],
      correctIndex: 0, correctAlternativeId: 'a1', topicIds: ['t1'],
      board: 'VUNESP', exam: 'Prova GCM 2025', role: 'Guarda Civil Municipal', year: 2025,
      sourceUrl: null, answerSourceUrl: null, sourceReference: 'Guarda Civil Municipal, questão 1 (prova.pdf)',
      model: null, rationale: null, createdAt: '2027-01-02T10:00:00Z',
      reports: [{ id: 'r1', reason: 'Conferir pontuação.', createdAt: '2027-01-02T11:00:00Z' }],
    };
    api.get.mockImplementation((url: string) => Promise.resolve(
      url === '/notices' ? [{ id: 'one', title: 'Concurso um', board: 'VUNESP' }] :
      url === '/capabilities' ? { ai: true } :
      url.startsWith('/topics') ? [{ id: 't1', name: 'Tema' }] :
      url.startsWith('/questions/summary') ? { total: 1, available: 0, inReview: 1, previousExam: 1, aiGenerated: 0, boards: ['VUNESP'] } :
      url === '/questions/q-pdf-1' ? pdfDetail :
      url.startsWith('/questions') ? { items: [{ ...pdfDetail, reportCount: 1 }], total: 1, page: 1 } : []));
    api.put.mockResolvedValue({ ...pdfDetail, available: true, version: 2 });

    const fixture = TestBed.createComponent(QuestionsPage), page = fixture.componentInstance;
    await fixture.whenStable(); fixture.detectChanges();

    await page.openEditor('q-pdf-1', true);
    await fixture.whenStable(); fixture.detectChanges();
    const editor = fixture.nativeElement.querySelector('.question-editor') as HTMLElement;
    const urlInput = editor.querySelector<HTMLInputElement>('[name="editSourceUrl"]')!;
    expect(urlInput.required).toBe(false);

    page.editOfficialConfirmed = true;
    await page.saveEdit({ invalid: false } as NgForm);
    expect(api.put).toHaveBeenCalledWith('/questions/q-pdf-1', expect.objectContaining({
      sourceUrl: null,
      available: true,
      officialAnswerConfirmed: true,
    }));
    fixture.destroy();
  });
});
