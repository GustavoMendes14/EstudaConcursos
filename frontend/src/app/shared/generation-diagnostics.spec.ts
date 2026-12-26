import { TestBed } from '@angular/core/testing';
import { describe, expect, it } from 'vitest';
import { GenerationDiagnostics } from './generation-diagnostics';

describe('Diagnóstico da revisão de questões', () => {
  it('mostra motivos e chamadas sem tratar tempo medido como cobrança e exibe texto externo sem executar HTML', async () => {
    await TestBed.configureTestingModule({ imports: [GenerationDiagnostics] }).compileComponents();
    const fixture = TestBed.createComponent(GenerationDiagnostics);
    fixture.componentRef.setInput('result', { stopReason: 'no_progress',
      rejectionReasons: [{ code: 'scope_mismatch', message: 'Conteúdo fora do cargo. <img src=x onerror=alert(1)>', count: 3 }],
      performance: { generationCalls: 4, reviewCalls: 4, generationMilliseconds: 1200, reviewMilliseconds: 800,
        generationInputCharacters: 5000, reviewInputCharacters: 6000 } });
    fixture.detectChanges();
    const root: HTMLElement = fixture.nativeElement;
    expect(root.textContent).toContain('Motivos das rejeições'); expect(root.textContent).toContain('Conteúdo fora do cargo');
    expect(root.textContent).toContain('duas rodadas'); expect(root.textContent).toContain('2.0 s');
    expect(root.textContent).toContain('não representam o consumo de tokens');
    expect(root.querySelector('img')).toBeNull(); fixture.destroy();
  });
  it('mantém resultados antigos sem diagnóstico disponíveis', async () => {
    await TestBed.configureTestingModule({ imports: [GenerationDiagnostics] }).compileComponents();
    const fixture = TestBed.createComponent(GenerationDiagnostics);
    fixture.componentRef.setInput('result', { accepted: 5, requested: 5 }); fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('details')).toBeNull(); fixture.destroy();
  });
});
