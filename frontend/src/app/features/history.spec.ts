import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { describe, it, expect, beforeEach, vi } from 'vitest';
import { Api } from '../core/api';
import { PerformanceReport } from '../core/models';
import { HistoryPage } from './history';

const sampleReport = (overrides: Partial<PerformanceReport> = {}): PerformanceReport => ({
  period: '30d',
  origin: null,
  contestId: 'c1',
  summary: {
    answered: 20,
    correct: 14,
    wrong: 6,
    accuracy: 70,
    byOrigin: [
      { origin: 'PreviousExam', answered: 8, correct: 6, wrong: 2, accuracy: 75 },
      { origin: 'AiGenerated', answered: 12, correct: 8, wrong: 4, accuracy: 66.7 },
    ],
    wrongNotebookCount: 3,
    dueForReviewCount: 5,
  },
  topics: [
    {
      topicId: 't-weak',
      topicName: 'Crase',
      parentTopicName: 'Língua Portuguesa',
      answered: 6,
      correct: 2,
      wrong: 4,
      accuracy: 33.3,
      wrongNotebookCount: 2,
      dueForReviewCount: 3,
    },
    {
      topicId: 't-strong',
      topicName: 'Constitucional',
      parentTopicName: null,
      answered: 10,
      correct: 9,
      wrong: 1,
      accuracy: 90,
      wrongNotebookCount: 0,
      dueForReviewCount: 1,
    },
  ],
  timeline: [
    { date: '2026-12-24', answered: 8, correct: 5, wrong: 3, accuracy: 62.5 },
    { date: '2026-12-26', answered: 12, correct: 9, wrong: 3, accuracy: 75 },
  ],
  ...overrides,
});

describe('Meu desempenho (HistoryPage)', () => {
  const api = { get: vi.fn(), post: vi.fn() };

  beforeEach(async () => {
    vi.resetAllMocks();
    localStorage.clear();
    api.get.mockImplementation((url: string) => {
      if (url === '/notices') return Promise.resolve([{ id: 'c1', title: 'Concurso A', board: 'VUNESP', role: '' }]);
      if (url.startsWith('/reporting/performance')) return Promise.resolve(sampleReport());
      if (url.startsWith('/history')) {
        return Promise.resolve({
          items: [{ id: 's1', createdAt: '2026-12-26T10:00:00Z', total: 10, answered: 10, correct: 8 }],
          total: 1,
          page: 1,
        });
      }
      return Promise.resolve([]);
    });

    await TestBed.configureTestingModule({
      imports: [HistoryPage],
      providers: [provideRouter([]), { provide: Api, useValue: api }],
    }).compileComponents();
  });

  it('carrega desempenho por tema, comparativo por origem, evolução e histórico com atalhos diretos', async () => {
    const fixture = TestBed.createComponent(HistoryPage);
    await fixture.whenStable();
    fixture.detectChanges();
    const root: HTMLElement = fixture.nativeElement;

    expect(api.get).toHaveBeenCalledWith(expect.stringContaining('/reporting/performance?contestId=c1&period=30d&tzOffsetMinutes='));
    expect(root.textContent).toContain('70%');
    expect(root.textContent).toContain('Concurso anterior');
    expect(root.textContent).toContain('Gerada por IA');
    expect(root.textContent).toContain('Crase');
    expect(root.textContent).toContain('Língua Portuguesa');

    const weakRow = root.querySelector('[data-topic-row="t-weak"]')!;
    const practiceLink = weakRow.querySelector<HTMLAnchorElement>('[data-action="practice-topic"]')!;
    const wrongLink = weakRow.querySelector<HTMLAnchorElement>('[data-action="review-topic-errors"]')!;
    expect(practiceLink.getAttribute('href')).toContain('/estudar');
    expect(practiceLink.getAttribute('href')).toContain('topicId=t-weak');
    expect(practiceLink.getAttribute('href')).toContain('mode=Random');
    expect(practiceLink.getAttribute('href')).toContain('origin=all');
    expect(wrongLink.getAttribute('href')).toContain('mode=WrongAnswers');

    // Strong topic has 0 pending errors -> no "Revisar erros" button
    const strongRow = root.querySelector('[data-topic-row="t-strong"]')!;
    expect(strongRow.querySelector('[data-action="review-topic-errors"]')).toBeNull();

    // Timeline bars rendered
    expect(root.querySelectorAll('.timeline-day')).toHaveLength(2);
    // Session history preserved
    expect(root.textContent).toContain('Histórico de sessões');
    fixture.destroy();
  });

  it('recarrega ao trocar período/origem, repassa a origem nos atalhos e descarta respostas atrasadas', async () => {
    const fixture = TestBed.createComponent(HistoryPage), page = fixture.componentInstance;
    await fixture.whenStable();
    fixture.detectChanges();

    let resolveSlow!: (value: unknown) => void;
    const previous = api.get.getMockImplementation()!;
    api.get.mockImplementationOnce((url: string) =>
      url.startsWith('/reporting/performance') ? new Promise(r => { resolveSlow = r; }) : previous(url));

    const slow = page.setPeriod('7d');
    api.get.mockImplementation((url: string) =>
      url.startsWith('/reporting/performance')
        ? Promise.resolve(sampleReport({ period: '90d', origin: 'PreviousExam' }))
        : previous(url));
    await page.setPeriod('90d');
    await page.setOrigin('PreviousExam');
    resolveSlow(sampleReport({ period: '7d', summary: { ...sampleReport().summary, answered: 999 } }));
    await slow;
    fixture.detectChanges();

    expect(page.performance()?.summary.answered).toBe(20);
    expect(api.get).toHaveBeenCalledWith(expect.stringContaining('period=90d'));
    expect(api.get).toHaveBeenCalledWith(expect.stringContaining('origin=PreviousExam'));

    const practiceLink = fixture.nativeElement.querySelector('[data-topic-row="t-weak"] [data-action="practice-topic"]') as HTMLAnchorElement;
    expect(practiceLink.getAttribute('href')).toContain('origin=PreviousExam');
    fixture.destroy();
  });

  it('exibe estado vazio limpo quando não há respostas no período preservando atalhos de pendências', async () => {
    api.get.mockImplementation((url: string) => {
      if (url === '/notices') return Promise.resolve([{ id: 'c1', title: 'Concurso A', board: 'VUNESP', role: '' }]);
      if (url.startsWith('/reporting/performance')) {
        return Promise.resolve(sampleReport({
          summary: {
            answered: 0, correct: 0, wrong: 0, accuracy: 0,
            byOrigin: [
              { origin: 'PreviousExam', answered: 0, correct: 0, wrong: 0, accuracy: 0 },
              { origin: 'AiGenerated', answered: 0, correct: 0, wrong: 0, accuracy: 0 },
            ],
            wrongNotebookCount: 2,
            dueForReviewCount: 4,
          },
          topics: [],
          timeline: [],
        }));
      }
      return Promise.resolve({ items: [], total: 0, page: 1 });
    });

    const fixture = TestBed.createComponent(HistoryPage);
    await fixture.whenStable();
    fixture.detectChanges();
    const root: HTMLElement = fixture.nativeElement;
    expect(root.textContent).toContain('Nenhuma resposta registrada neste período');
    expect(root.querySelector('[data-action="shortcut-wrong"]')?.textContent).toContain('2');
    expect(root.querySelector('[data-action="shortcut-spaced"]')?.textContent).toContain('4');
    fixture.destroy();
  });

  it('expõe aria-pressed nos filtros de período e origem', async () => {
    const fixture = TestBed.createComponent(HistoryPage);
    await fixture.whenStable();
    fixture.detectChanges();
    const root: HTMLElement = fixture.nativeElement;
    const periodBtns = Array.from<HTMLButtonElement>(root.querySelectorAll('[aria-label="Período de análise"] button'));
    const originBtns = Array.from<HTMLButtonElement>(root.querySelectorAll('[aria-label="Origem das questões"] button'));
    expect(periodBtns.find(b => b.textContent?.includes('30 dias'))?.getAttribute('aria-pressed')).toBe('true');
    expect(periodBtns.find(b => b.textContent?.includes('7 dias'))?.getAttribute('aria-pressed')).toBe('false');
    expect(originBtns.find(b => b.textContent?.includes('Todas'))?.getAttribute('aria-pressed')).toBe('true');
    expect(originBtns.find(b => b.textContent?.includes('Concurso anterior'))?.getAttribute('aria-pressed')).toBe('false');
    fixture.destroy();
  });

  it('limpa dados do concurso anterior ao falhar troca de concurso e não trava carregamento se notices falhar', async () => {
    const fixture = TestBed.createComponent(HistoryPage), page = fixture.componentInstance;
    await fixture.whenStable();
    fixture.detectChanges();
    expect(page.performance()?.contestId).toBe('c1');

    api.get.mockRejectedValue(new Error('Falha de rede'));
    await page.changeContest();
    fixture.detectChanges();
    expect(page.performance()).toBeNull();
    expect(page.performanceError()).toContain('Falha de rede');
    expect(fixture.nativeElement.textContent).not.toContain('Carregando análise de desempenho');
    fixture.destroy();

    // Also verify initialize failure when /notices rejects
    vi.resetAllMocks();
    api.get.mockRejectedValue(new Error('Concursos indisponíveis'));
    const failedFixture = TestBed.createComponent(HistoryPage);
    await failedFixture.whenStable();
    failedFixture.detectChanges();
    expect(failedFixture.componentInstance.performanceError()).toContain('Concursos indisponíveis');
    expect(failedFixture.nativeElement.textContent).not.toContain('Carregando análise de desempenho');
    failedFixture.destroy();
  });
});
