import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { Api } from '../core/api';
import { Notice } from '../core/models';
import { NoticesPage } from './notices';

function choosePdf(root: HTMLElement): void {
  const input = root.querySelector<HTMLInputElement>('input[type="file"]')!;
  Object.defineProperty(input, 'files', { value: [new File(['%PDF-fixture'], 'arquivo.pdf', { type: 'application/pdf' })] });
  input.dispatchEvent(new Event('change'));
}

describe('Nome do concurso no cadastro', () => {
  const api = { get: vi.fn(), post: vi.fn() };
  let notices: Notice[];
  beforeEach(async () => {
    vi.resetAllMocks(); localStorage.clear(); notices = [];
    api.get.mockImplementation((url: string) => Promise.resolve(
      url === '/notices' ? notices : url === '/capabilities' ? { ai: true } : []));
    api.post.mockResolvedValue({ id: 'job' });
    await TestBed.configureTestingModule({ imports: [NoticesPage],
      providers: [provideRouter([]), { provide: Api, useValue: api }] }).compileComponents();
  });

  it('envia o nome digitado com o PDF e exibe o nome salvo ao recarregar a lista', async () => {
    const fixture = TestBed.createComponent(NoticesPage), page = fixture.componentInstance;
    await fixture.whenStable(); fixture.detectChanges(); await fixture.whenStable();
    const root: HTMLElement = fixture.nativeElement;
    const input = root.querySelector<HTMLInputElement>('[name="title"]')!;
    expect(input.maxLength).toBe(300);
    input.value = 'Guarda Municipal 2026'; input.dispatchEvent(new Event('input'));
    choosePdf(root);
    api.post.mockImplementation(async () => {
      notices = [{ id: 'contest', title: 'Guarda Municipal 2026', fileName: 'arquivo.pdf', board: '', role: '',
        createdAt: '2026-11-30T12:00:00Z', topics: [] }];
      return { id: 'job' };
    });
    await fixture.whenStable(); fixture.detectChanges();
    root.querySelector<HTMLButtonElement>('form button.primary')!.click();
    await fixture.whenStable(); fixture.detectChanges();
    expect(api.post).toHaveBeenCalledTimes(1);
    const [url, data] = api.post.mock.calls[0] as [string, FormData];
    expect(url).toBe('/notices'); expect(data.get('title')).toBe('Guarda Municipal 2026');
    expect(data.get('file')).toBeInstanceOf(File);
    expect(root.querySelector('.notice-card h3')?.textContent).toBe('Guarda Municipal 2026');
    fixture.destroy();
  });

  it('permite enviar o edital sem preencher o nome', async () => {
    const fixture = TestBed.createComponent(NoticesPage);
    await fixture.whenStable(); fixture.detectChanges(); await fixture.whenStable();
    choosePdf(fixture.nativeElement);
    await fixture.whenStable(); fixture.detectChanges();
    const button = fixture.nativeElement.querySelector('form button.primary') as HTMLButtonElement;
    expect(button.disabled).toBe(false); button.click(); await fixture.whenStable();
    const data = api.post.mock.calls[0][1] as FormData;
    expect(data.get('title')).toBe(''); fixture.destroy();
  });

  it('bloqueia nome acima do limite e mantém os dados após erro de envio', async () => {
    const fixture = TestBed.createComponent(NoticesPage), page = fixture.componentInstance;
    await fixture.whenStable(); fixture.detectChanges(); await fixture.whenStable();
    const root: HTMLElement = fixture.nativeElement;
    choosePdf(root);
    const input = root.querySelector<HTMLInputElement>('[name="title"]')!;
    input.value = 'x'.repeat(301); input.dispatchEvent(new Event('input'));
    await fixture.whenStable(); fixture.detectChanges();
    const button = fixture.nativeElement.querySelector('form button.primary') as HTMLButtonElement;
    expect(button.disabled).toBe(true); expect(api.post).not.toHaveBeenCalled();
    input.value = 'Meu concurso'; input.dispatchEvent(new Event('input'));
    api.post.mockRejectedValueOnce(new Error('Falha no envio'));
    await fixture.whenStable(); fixture.detectChanges();
    button.click(); await fixture.whenStable(); fixture.detectChanges();
    expect(page.error()).toBe('Falha no envio'); expect(page.title).toBe('Meu concurso');
    expect(page.file?.name).toBe('arquivo.pdf'); expect(page.busy()).toBe(false);
    fixture.destroy();
  });
});
