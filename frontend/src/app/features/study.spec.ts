import { TestBed } from '@angular/core/testing';
import { ActivatedRoute, convertToParamMap, provideRouter } from '@angular/router';
import { of } from 'rxjs';
import { Api, ApiError } from '../core/api';
import { StudyPage } from './study';
import { StudySession } from '../core/models';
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
