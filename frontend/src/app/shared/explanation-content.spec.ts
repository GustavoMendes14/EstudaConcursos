import { TestBed } from '@angular/core/testing';
import { describe, expect, it } from 'vitest';
import { ExplanationContent } from './explanation-content';
describe('Leitura da explicação', () => {
  it('organiza títulos, parágrafos e listas preservando conteúdo externo como texto', () => {
    const fixture = TestBed.createComponent(ExplanationContent);
    fixture.componentRef.setInput('text', '## Raciocínio\nPrimeiro parágrafo.\n\nSegundo parágrafo.\n**Alternativas**\n- Item A\n- <img src=x onerror=alert(1)>');
    fixture.detectChanges();
    const root: HTMLElement = fixture.nativeElement;
    expect(root.querySelectorAll('h4').length).toBe(2); expect(root.querySelectorAll('p').length).toBe(2);
    expect(root.querySelectorAll('li').length).toBe(2); expect(root.querySelector('img')).toBeNull();
    expect(root.textContent).toContain('<img src=x onerror=alert(1)>');
  });
});
