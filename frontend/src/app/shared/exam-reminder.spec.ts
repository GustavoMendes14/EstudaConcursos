import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { Api, Auth } from '../core/api';
import { CalendarContest, CalendarEvent, User } from '../core/models';
import { daysUntilDate, localDay } from '../core/calendar-dates';
import { ExamReminder, upcomingExams } from './exam-reminder';

const event = (date: string | null, kind = 'Exam', endsOn: string | null = null): CalendarEvent => ({
  id: `${date}-${kind}`, title: 'Prova objetiva', kind, startsOn: date, endsOn, notes: '', source: 'Ai', page: 1, evidence: 'Trecho sintético.'
});
const contest = (events: CalendarEvent[]): CalendarContest => ({id:'contest',title:'Concurso de teste',role:'Analista',board:'VUNESP',revision:1,extractedAt:null,events,rejected:0});
describe('Datas dos avisos de prova', () => {
  it('inclui hoje, amanhã e até sete dias, excluindo outras etapas, data ausente, inválida e prova passada', () => {
    const items = [event('2026-12-05'), event('2026-12-06'), event('2026-12-12'), event('2026-12-13'),
      event('2026-12-04'), event(null), event('2026-12-06', 'Payment'), event('2026-02-30')];
    expect(upcomingExams([contest(items)], '2026-12-05').map(e => e.days)).toEqual([0,1,7]);
  });
  it('calcula a virada de mês e ano usando dias civis', () => {
    expect(daysUntilDate('2027-01-02', '2026-12-29')).toBe(4);
    expect(daysUntilDate('2028-03-01', '2028-02-28')).toBe(2);
    expect(daysUntilDate('2026-11-02', '2026-10-31')).toBe(2);
    expect(localDay(new Date(2026,11,5,23,50))).toBe('2026-12-05');
  });
  it('mantém o aviso durante um intervalo de provas e o remove após o fim', () => {
    const items = [contest([event('2026-12-03','Exam','2026-12-07')])];
    expect(upcomingExams(items,'2026-12-05')[0]).toMatchObject({days:0,ongoing:true});
    expect(upcomingExams(items,'2026-12-08')).toHaveLength(0);
  });
  it('ordena provas de concursos diferentes pela proximidade', () => {
    const first = contest([event('2026-12-12')]);
    const second = {...contest([event('2026-12-06')]),id:'second',title:'Outro concurso'};
    expect(upcomingExams([first,second],'2026-12-05').map(e => e.contest.id)).toEqual(['second','contest']);
  });
});

describe('Aviso de prova próxima na aplicação', () => {
  const api = {get:vi.fn()};
  const user = signal<User | null>({id:'alice',displayName:'Alice',email:'alice@example.invalid'});
  beforeEach(async () => {
    vi.resetAllMocks(); user.set({id:'alice',displayName:'Alice',email:'alice@example.invalid'});
    api.get.mockResolvedValue([contest([event('2026-12-10')])]);
    await TestBed.configureTestingModule({imports:[ExamReminder],providers:[provideRouter([]),
      {provide:Api,useValue:api},{provide:Auth,useValue:{user}}]}).compileComponents();
  });
  afterEach(() => vi.useRealTimers());
  async function setup() {
    const fixture = TestBed.createComponent(ExamReminder); fixture.componentInstance.today.set('2026-12-05');
    fixture.detectChanges(); await fixture.whenStable(); fixture.detectChanges(); return fixture;
  }
  it('mostra aviso, concurso, cargo, data e acesso à agenda sem chamada de IA',async()=>{
    const f = await setup(); const root:HTMLElement=f.nativeElement;
    expect(root.querySelector('[role="status"]')).not.toBeNull();
    expect(root.textContent).toContain('faltam 5 dias'); expect(root.textContent).toContain('Concurso de teste');
    expect(root.textContent).toContain('Analista'); expect(root.textContent).toContain('10/12/2026');
    expect(root.querySelector('a')?.getAttribute('href')).toBe('/agenda');
    expect(api.get).toHaveBeenCalledWith('/calendar'); f.destroy();
  });
  it('destaca hoje e amanhã e deixa de mostrar após a prova',async()=>{
    const f = await setup();
    f.componentInstance.today.set('2026-12-09'); f.detectChanges(); expect(f.nativeElement.textContent).toContain('Sua prova é amanhã');
    f.componentInstance.today.set('2026-12-10'); f.detectChanges(); expect(f.nativeElement.textContent).toContain('Sua prova é hoje');
    expect(f.nativeElement.querySelector('.exam-today')).not.toBeNull();
    f.componentInstance.today.set('2026-12-11'); f.detectChanges(); expect(f.nativeElement.querySelector('[role="status"]')).toBeNull(); f.destroy();
  });
  it('não mostra aviso para prova distante nem para data a confirmar',async()=>{
    api.get.mockResolvedValue([contest([event('2027-01-17'),event(null)])]);
    const f = await setup(); expect(f.nativeElement.querySelector('aside')).toBeNull(); f.destroy();
  });
  it('limita a três avisos visíveis e informa os demais',async()=>{
    api.get.mockResolvedValue([contest([event('2026-12-06'),event('2026-12-07'),event('2026-12-08'),event('2026-12-09')])]);
    const f = await setup(); expect(f.nativeElement.querySelectorAll('.exam-reminder')).toHaveLength(3);
    expect(f.nativeElement.textContent).toContain('Mais 1 etapa(s)'); f.destroy();
  });
  it('remove dados de outra conta e ignora resposta atrasada após trocar usuário',async()=>{
    const f = await setup();
    let respond!: (value: CalendarContest[]) => void;
    api.get.mockReturnValueOnce(new Promise<CalendarContest[]>(resolve=>respond=resolve));
    const oldRequest = f.componentInstance.refresh();
    user.set({id:'bob',displayName:'Bob',email:'bob@example.invalid'}); api.get.mockResolvedValue([]);
    f.detectChanges(); await f.whenStable();
    respond([contest([event('2026-12-06')])]); await oldRequest; f.detectChanges();
    expect(f.nativeElement.textContent).not.toContain('Concurso de teste');
    user.set(null); f.detectChanges(); await f.whenStable(); expect(f.componentInstance.reminders()).toEqual([]); f.destroy();
  });
  it('recupera falha na consulta sem manter datas antigas como atuais',async()=>{
    const f = await setup(); api.get.mockRejectedValueOnce(new Error('indisponível'));
    await f.componentInstance.refresh(); f.detectChanges(); expect(f.nativeElement.querySelector('aside')).toBeNull();
    api.get.mockResolvedValue([contest([event('2026-12-10')])]); await f.componentInstance.refresh(); f.detectChanges();
    expect(f.nativeElement.textContent).toContain('faltam 5 dias'); f.destroy();
  });
  it('recalcula a virada do dia e encerra a atualização periódica ao destruir a tela',async()=>{
    vi.useFakeTimers({toFake:['Date','setInterval','clearInterval']}); vi.setSystemTime(new Date(2026,11,5,23,59));
    api.get.mockResolvedValue([contest([event('2026-12-06')])]); const f=await setup();
    expect(f.componentInstance.reminders()[0].days).toBe(1);
    vi.setSystemTime(new Date(2026,11,6,0,1)); await vi.advanceTimersByTimeAsync(60000); f.detectChanges();
    expect(f.componentInstance.reminders()[0].days).toBe(0);
    const calls=api.get.mock.calls.length; f.destroy(); await vi.advanceTimersByTimeAsync(120000); expect(api.get.mock.calls).toHaveLength(calls);
  });
});
