import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { describe, it, expect, beforeEach, vi } from 'vitest';
import { Api, Auth } from '../core/api';
import { Dashboard } from '../core/models';
import { DashboardPage } from './dashboard';

const sampleDashboard = (overrides: Partial<Dashboard> = {}): Dashboard => ({
  topics: 10,
  questions: 40,
  answered: 25,
  correct: 18,
  accuracy: 72,
  recentSessions: [],
  unansweredCount: 15,
  wrongNotebookCount: 4,
  dueForReviewCount: 7,
  weakestTopics: [
    { topicId: 't1', topicName: 'Pontuação', parentTopicName: 'Português', answered: 5, correct: 1, wrong: 4, accuracy: 20 },
    { topicId: 't2', topicName: 'Atos Administrativos', parentTopicName: 'Direito', answered: 4, correct: 2, wrong: 2, accuracy: 50 },
  ],
  ...overrides,
});

describe('Painel inicial (DashboardPage)', () => {
  const api = { get: vi.fn(), post: vi.fn() };
  const auth = { user: () => ({ id: 'u1', displayName: 'Ana Silva', email: 'ana@example.invalid' }) };

  beforeEach(async () => {
    vi.resetAllMocks();
    localStorage.clear();
    api.get.mockImplementation((url: string) => {
      if (url === '/notices') return Promise.resolve([{ id: 'c1', title: 'Concurso A', board: 'VUNESP', role: '' }]);
      if (url.startsWith('/dashboard')) return Promise.resolve(sampleDashboard());
      return Promise.resolve([]);
    });

    await TestBed.configureTestingModule({
      imports: [DashboardPage],
      providers: [
        provideRouter([]),
        { provide: Api, useValue: api },
        { provide: Auth, useValue: auth },
      ],
    }).compileComponents();
  });

  it('mostra o cartão Sua revisão de hoje e os pontos fracos com atalhos usando origin=all', async () => {
    const fixture = TestBed.createComponent(DashboardPage);
    await fixture.whenStable();
    fixture.detectChanges();
    const root: HTMLElement = fixture.nativeElement;

    const spaced = root.querySelector<HTMLAnchorElement>('[data-action="review-spaced"]')!;
    const wrong = root.querySelector<HTMLAnchorElement>('[data-action="review-wrong"]')!;
    const unanswered = root.querySelector<HTMLAnchorElement>('[data-action="review-unanswered"]')!;
    expect(spaced.textContent).toContain('7');
    expect(spaced.getAttribute('href')).toContain('mode=SpacedReview');
    expect(spaced.getAttribute('href')).toContain('origin=all');
    expect(wrong.textContent).toContain('4');
    expect(wrong.getAttribute('href')).toContain('mode=WrongAnswers');
    expect(wrong.getAttribute('href')).toContain('origin=all');
    expect(unanswered.textContent).toContain('15');
    expect(unanswered.getAttribute('href')).toContain('mode=Unanswered');
    expect(unanswered.getAttribute('href')).toContain('origin=all');

    const weakLink = root.querySelector<HTMLAnchorElement>('[data-weak-topic="t1"]')!;
    expect(weakLink.textContent).toContain('Pontuação');
    expect(weakLink.textContent).toContain('20%');
    expect(weakLink.getAttribute('href')).toContain('topicId=t1');
    expect(weakLink.getAttribute('href')).toContain('mode=Random');
    expect(weakLink.getAttribute('href')).toContain('origin=all');
    fixture.destroy();
  });

  it('renderiza normalmente sem pontos fracos quando o usuário ainda não respondeu questões', async () => {
    api.get.mockImplementation((url: string) => {
      if (url === '/notices') return Promise.resolve([]);
      if (url.startsWith('/dashboard')) {
        return Promise.resolve(sampleDashboard({
          answered: 0, correct: 0, accuracy: 0,
          wrongNotebookCount: 0, dueForReviewCount: 0, weakestTopics: [],
        }));
      }
      return Promise.resolve([]);
    });

    const fixture = TestBed.createComponent(DashboardPage);
    await fixture.whenStable();
    fixture.detectChanges();
    const root: HTMLElement = fixture.nativeElement;
    expect(root.querySelector('[data-weak-topic]')).toBeNull();
    expect(root.querySelector('[data-action="review-spaced"]')).not.toBeNull();
    fixture.destroy();
  });

  it('limpa dados do concurso anterior quando a recarga após trocar concurso falha', async () => {
    const fixture = TestBed.createComponent(DashboardPage), page = fixture.componentInstance;
    await fixture.whenStable();
    fixture.detectChanges();
    expect(page.data()?.answered).toBe(25);

    api.get.mockRejectedValueOnce(new Error('Falha ao carregar painel'));
    await page.changeContest();
    fixture.detectChanges();
    expect(page.data()).toBeNull();
    expect(page.error()).toContain('Falha ao carregar painel');
    fixture.destroy();
  });
});
