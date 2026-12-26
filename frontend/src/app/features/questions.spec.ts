import { TestBed } from '@angular/core/testing';
import { NgForm } from '@angular/forms';
import { provideRouter } from '@angular/router';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { Api, Auth } from '../core/api';
import { Contests } from '../core/contests';
import { QuestionsPage } from './questions';
describe('Questões por concurso', () => {
  const api = { get: vi.fn(), post: vi.fn() };
  beforeEach(async () => {
    vi.resetAllMocks(); localStorage.clear();
    api.get.mockImplementation((url: string) => Promise.resolve(
      url === '/notices' ? [{ id: 'one', title: 'Concurso um', board: 'Banca um' }, { id: 'two', title: 'Concurso dois', board: 'Banca dois' }] :
      url === '/capabilities' ? { ai: true } : url.startsWith('/topics') ? [{ id: url.includes('two') ? 't2' : 't1', name: 'Tema' }] :
      url.startsWith('/questions') ? { items: [], total: 0, page: 1 } : []));
    api.post.mockResolvedValue({ id: 'job' });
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
});
