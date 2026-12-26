import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { describe, it, expect, beforeEach, vi } from 'vitest';
import { Api } from '../core/api';
import { CalendarContest, CalendarEvent, Job } from '../core/models';
import { CalendarPage } from './calendar';

const sample = (): CalendarContest => ({ id: 'contest', title: 'Prefeitura de teste', role: 'Guarda Municipal', board: 'VUNESP', revision: 2,
  extractedAt: '2026-12-05T10:00:00Z', rejected: 0, events: [
    { id: 'registration', title: 'Inscrições', kind: 'Registration', startsOn: '2026-12-01', endsOn: '2026-12-10', notes: '', source: 'Ai', page: 2, evidence: 'Inscrições de 01/12/2026 a 10/12/2026.' },
    { id: 'exam', title: 'Prova objetiva', kind: 'Exam', startsOn: '2026-12-15', endsOn: null, notes: 'Horário a divulgar.', source: 'Ai', page: 3, evidence: 'Prova em 15/12/2026.' },
    { id: 'appeal', title: 'Recursos', kind: 'Appeal', startsOn: null, endsOn: null, notes: '', source: 'Ai', page: 4, evidence: 'Data a definir.' },
    { id: 'old', title: 'Pagamento encerrado', kind: 'Payment', startsOn: '2026-11-20', endsOn: null, notes: '', source: 'Manual', page: null, evidence: '' },
] });
describe('Agenda dos concursos', () => {
  const api = { get: vi.fn(), post: vi.fn(), put: vi.fn() };
  beforeEach(async () => {
    vi.resetAllMocks(); localStorage.clear();
    api.get.mockImplementation((url: string) => Promise.resolve(url === '/calendar' ? [sample()] : []));
    await TestBed.configureTestingModule({ imports: [CalendarPage], providers: [provideRouter([]), { provide: Api, useValue: api }] }).compileComponents();
  });
  async function setup() {
    const fixture = TestBed.createComponent(CalendarPage); fixture.componentInstance.today.set('2026-12-05');
    fixture.componentInstance.month.set(new Date(2026, 11, 1)); fixture.detectChanges(); await fixture.whenStable(); fixture.detectChanges(); return fixture;
  }
  const task = (status: Job['status'] = 'Processing', kind: Job['kind'] = 'ExtractNoticeDates'): Job => ({ id: 'dates-job', contestId: 'contest', kind, status, attempts: 1, createdAt: '2026-12-05T10:00:00Z', error: null, result: null });
  it('mostra no topo e no concurso que a IA está analisando o edital e bloqueia reenvio', async () => {
    const f = await setup(), page = f.componentInstance;
    page.receiveJobs([task()]); f.detectChanges();
    expect(f.nativeElement.querySelector('.calendar-analysis').textContent).toContain('A IA está analisando o edital para identificar as datas do concurso.');
    expect(f.nativeElement.querySelector('.calendar-analysis').textContent).toContain('Prefeitura de teste');
    expect(f.nativeElement.querySelector('.contest-analysis-status').textContent).toContain('A IA está analisando');
    expect(f.nativeElement.querySelector('.calendar-contests .event-actions button').disabled).toBe(true);
    await page.extract(page.contests()[0]); expect(api.post).not.toHaveBeenCalled(); f.destroy();
  });
  it('distingue espera na fila de análise e também acompanha o envio de edital', async () => {
    const f = await setup(), page = f.componentInstance;
    page.receiveJobs([task('Queued', 'AnalyzeNotice')]); f.detectChanges();
    expect(f.nativeElement.querySelector('.calendar-analysis').textContent).toContain('Aguardando a IA começar');
    expect(f.nativeElement.querySelector('.calendar-analysis').textContent).not.toContain('A IA está analisando');
    page.receiveJobs([task('Processing', 'AnalyzeNotice')]); f.detectChanges();
    expect(f.nativeElement.querySelector('.calendar-analysis').textContent).toContain('A IA está analisando'); f.destroy();
  });
  it('exibe a análise já no aceite e preserva o aviso diante de uma consulta atrasada', async () => {
    const f = await setup(), page = f.componentInstance;
    api.post.mockResolvedValue(task('Queued')); await page.extract(page.contests()[0]);
    page.receiveJobs([]); expect(page.activeJobs()).toHaveLength(1);
    page.receiveJobs([task('Processing')]); expect(page.activeJobs()[0].status).toBe('Processing');
    page.receiveJobs([task('Completed')]); f.detectChanges();
    expect(page.activeJobs()).toHaveLength(0); expect(f.nativeElement.querySelector('.calendar-analysis')).toBeNull(); f.destroy();
  });
  it('remove a mensagem em falha e permite nova tentativa sem ignorar o filtro de concurso', async () => {
    const f = await setup(), page = f.componentInstance;
    page.receiveJobs([task()]); page.contestId.set('outro'); f.detectChanges();
    expect(f.nativeElement.querySelector('.calendar-analysis')).toBeNull();
    page.contestId.set(''); page.receiveJobs([task('Failed')]); f.detectChanges();
    expect(page.activeJob('contest')).toBeUndefined();
    expect(f.nativeElement.querySelector('.calendar-contests .event-actions button').disabled).toBe(false); f.destroy();
  });
  it('separa próximas, encerradas e indefinidas e destaca inscrições em andamento', async () => {
    const f = await setup(), page = f.componentInstance;
    expect(page.visible().map(e => e.id)).toEqual(['registration', 'exam', 'appeal']);
    expect(page.nextSeven()).toBe(1); expect(page.pending()).toBe(1); expect(page.nextExam()?.id).toBe('exam');
    expect(page.status(sample().events[0])).toBe('Em andamento');
    page.period.set('past'); expect(page.visible().map(e => e.id)).toEqual(['old']);
    page.period.set('pending'); expect(page.visible().map(e => e.id)).toEqual(['appeal']);
    f.destroy();
  });
  it('filtra concursos, tipo, busca e dia incluindo dias no meio de um intervalo', async () => {
    const f = await setup(), page = f.componentInstance;
    page.selectedDay.set('2026-12-05'); expect(page.visible().map(e => e.id)).toEqual(['registration']);
    page.selectedDay.set(''); page.kind.set('Exam'); expect(page.visible()).toHaveLength(1);
    page.search.set('outro'); expect(page.visible()).toHaveLength(0);
    page.search.set(''); page.contestId.set('outro'); expect(page.visible()).toHaveLength(0);
    f.destroy();
  });
  it('navega meses e inclui marcador nos dias de intervalo sem converter data para o dia anterior', async () => {
    const f = await setup(), page = f.componentInstance;
    expect(page.days().find(d => d.number === 5)?.count).toBe(1);
    expect(f.nativeElement.textContent).toContain('15/12/2026');
    page.moveMonth(1); expect(page.month().getFullYear()).toBe(2027); expect(page.month().getMonth()).toBe(0);
    page.moveMonth(-1); expect(page.month().getMonth()).toBe(11); f.destroy();
  });
  it('salva uma alteração com a revisão atual e preserva os outros eventos', async () => {
    const f = await setup(), page = f.componentInstance, contest = page.contests()[0];
    api.put.mockResolvedValue({ ...contest, revision: 3 });
    page.edit(contest, contest.events[1]); page.draft.startsOn = '2026-12-16'; await page.save();
    const [url, body] = api.put.mock.calls[0]; expect(url).toBe('/calendar/contest'); expect(body.revision).toBe(2);
    expect(body.events).toHaveLength(4); expect(body.events.find((e: CalendarEvent) => e.id === 'exam').startsOn).toBe('2026-12-16');
    expect(page.editor()).toBeNull(); expect(page.success()).toContain('salva'); f.destroy();
  });
  it('preserva o formulário em conflito e permite tentar novamente após erro', async () => {
    const f = await setup(), page = f.componentInstance;
    page.edit(page.contests()[0]); page.draft.title = 'Nova etapa';
    api.put.mockRejectedValueOnce(new Error('A agenda mudou. Atualize.')); await page.save();
    expect(page.editor()).not.toBeNull(); expect(page.draft.title).toBe('Nova etapa'); expect(page.error()).toContain('agenda mudou'); expect(page.busy()).toBe(''); f.destroy();
  });
  it('rejeita intervalo invertido antes de enviar e aceita etapa ainda sem data', async () => {
    const f = await setup(), page = f.componentInstance;
    page.edit(page.contests()[0]); page.draft.title = 'Recurso'; page.draft.startsOn = '2027-01-10'; page.draft.endsOn = '2027-01-09';
    await page.save(); expect(api.put).not.toHaveBeenCalled(); expect(page.error()).toContain('data final');
    page.draft.startsOn = null; page.draft.endsOn = null; api.put.mockResolvedValue(sample()); await page.save();
    expect(api.put).toHaveBeenCalledOnce(); f.destroy();
  });
  it('agenda a extração de um edital antigo sem duplicar o envio enquanto aguarda', async () => {
    const f = await setup(), page = f.componentInstance;
    let complete!: (value: unknown) => void; api.post.mockReturnValue(new Promise(resolve => complete = resolve));
    const task = page.extract(page.contests()[0]); await page.extract(page.contests()[0]); expect(api.post).toHaveBeenCalledOnce();
    complete({}); await task; expect(api.post).toHaveBeenCalledWith('/calendar/contest/extract'); expect(page.success()).toContain('solicitada'); f.destroy();
  });
  it('mostra a fonte como texto e constrói link apenas para o PDF do próprio concurso', async () => {
    const f = await setup(), page = f.componentInstance;
    page.contests.update(items => [{ ...items[0], events: [{ ...items[0].events[1], evidence: '<script>alert(1)</script>' }] }]); f.detectChanges();
    expect(f.nativeElement.querySelector('script')).toBeNull();
    expect(f.nativeElement.querySelector('blockquote').textContent).toContain('<script>');
    expect(f.nativeElement.querySelector('.event-evidence a').getAttribute('href')).toBe('/api/notices/contest/file#page=3'); f.destroy();
  });
  it('permite recuperação de falha de carregamento sem estado vazio enganoso', async () => {
    api.get.mockRejectedValueOnce(new Error('Servidor indisponível')); const f = await setup();
    expect(f.componentInstance.error()).toBe('Servidor indisponível'); expect(f.nativeElement.textContent).not.toContain('Sua agenda começa');
    await f.componentInstance.load(); expect(f.componentInstance.contests()).toHaveLength(1); f.destroy();
  });
});
