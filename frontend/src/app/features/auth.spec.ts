import { TestBed } from '@angular/core/testing';
import { signal } from '@angular/core';
import { provideRouter } from '@angular/router';
import { Auth } from '../core/api';
import { AuthPage } from './auth';
import { describe, it, expect } from 'vitest';

describe('Validação da entrada e cadastro', () => {
  it('aceita credenciais provisionadas na entrada e mantém as regras do cadastro', async () => {
    await TestBed.configureTestingModule({
      imports: [AuthPage],
      providers: [
        provideRouter([]),
        { provide: Auth, useValue: { user: signal(null), connectionError: signal('') } },
      ],
    }).compileComponents();
    const fixture = TestBed.createComponent(AuthPage);
    const component = fixture.componentInstance;
    component.email = 'fixture-operator';
    component.password = 'x7';
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();
    const submit = (): HTMLButtonElement => fixture.nativeElement.querySelector('button[type="submit"], button.button.primary');
    expect(submit().disabled).toBe(false);

    component.toggle();
    component.name = 'Fixture';
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();
    expect(submit().disabled).toBe(true);

    const emailInput: HTMLInputElement = fixture.nativeElement.querySelector('input[name="email"]');
    const passwordInput: HTMLInputElement = fixture.nativeElement.querySelector('input[name="password"]');
    emailInput.value = 'fixture@example.invalid';
    emailInput.dispatchEvent(new Event('input', { bubbles: true }));
    passwordInput.value = 'ValidFixture2026';
    passwordInput.dispatchEvent(new Event('input', { bubbles: true }));
    await fixture.whenStable();
    fixture.detectChanges();
    expect(submit().disabled).toBe(false);
  });
});
