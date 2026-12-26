import { Component, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';
import { describe, it, expect, vi } from 'vitest';
import { App } from './app';
import { Api, Auth } from './core/api';
import { ChatGptState } from './core/chatgpt';
@Component({template:'<h1>Tela de teste</h1>'}) class Screen {}
describe('Navegação principal', () => {
  async function setup() {
    await TestBed.configureTestingModule({imports:[App], providers:[
      provideRouter([{path:'',component:Screen},{path:'agenda',component:Screen},{path:'estudar/:id',component:Screen}]),
      {provide:Auth,useValue:{user:signal({displayName:'Usuária de teste'}),logout:vi.fn()}},
      {provide:Api,useValue:{get:vi.fn().mockResolvedValue([])}},
      {provide:ChatGptState,useValue:{status:signal(null),load:vi.fn().mockResolvedValue(undefined)}}
    ]}).compileComponents();
    const fixture = TestBed.createComponent(App); fixture.detectChanges(); await fixture.whenStable(); return fixture;
  }
  it('agrupa todas as abas e oferece menu móvel e saída da conta',async()=>{
    const f = await setup();
    expect(f.nativeElement.querySelectorAll('.nav-group')).toHaveLength(3);
    expect(f.nativeElement.querySelectorAll('#main-navigation a')).toHaveLength(10);
    expect(f.nativeElement.querySelector('a[href="/agenda"]').textContent).toContain('Agenda dos concursos');
    const button = f.nativeElement.querySelector('.mobile-menu-button'); button.click(); f.detectChanges();
    expect(button.getAttribute('aria-expanded')).toBe('true'); expect(f.nativeElement.querySelector('.sidebar').classList.contains('menu-open')).toBe(true);
    expect(f.nativeElement.querySelector('button[title="Sair"]')).not.toBeNull(); f.destroy();
  });
  it('mantém a seção de estudo ativa em sessões e fecha o menu ao navegar',async()=>{
    const f = await setup(); f.componentInstance.menuOpen.set(true);
    await TestBed.inject(Router).navigateByUrl('/estudar/session'); f.detectChanges();
    expect(f.componentInstance.menuOpen()).toBe(false); expect(f.componentInstance.currentPage()).toBe('Hora de estudar');
    expect(f.nativeElement.querySelector('a[href="/estudar"]').getAttribute('aria-current')).toBe('page');
    expect(f.nativeElement.querySelector('.skip-link').getAttribute('href')).toBe('#main-content'); f.destroy();
  });
});
