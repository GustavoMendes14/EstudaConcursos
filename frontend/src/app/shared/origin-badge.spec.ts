import { TestBed } from '@angular/core/testing';
import { describe, expect, it } from 'vitest';
import { OriginBadge } from './origin-badge';
describe('Origem da questão', () => {
  it('distingue questão anterior e autoral pela origem persistida', () => {
    const fixture = TestBed.createComponent(OriginBadge);
    fixture.componentRef.setInput('origin', 'PreviousExam'); fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toBe('Concurso anterior');
    expect(fixture.nativeElement.querySelector('.ai-badge')).toBeNull();
    fixture.componentRef.setInput('origin', 'AiGenerated'); fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toBe('Gerada por IA');
    expect(fixture.nativeElement.querySelector('.exam-badge')).toBeNull();
    fixture.componentRef.setInput('origin', 'Unexpected'); fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toBe('Origem não informada');
  });
});
