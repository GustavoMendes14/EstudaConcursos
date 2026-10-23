import { Component, computed, input } from '@angular/core';

type Block = { kind: 'heading' | 'paragraph' | 'list'; text: string; items: string[] };
@Component({ selector: 'app-explanation-content', template: `
  <div class="explanation-reading">
    @for (block of blocks(); track $index) {
      @switch (block.kind) {
        @case ('heading') { <h4>{{block.text}}</h4> }
        @case ('list') { <ul>@for (item of block.items; track $index) { <li>{{item}}</li> }</ul> }
        @default { <p class="reading-text">{{block.text}}</p> }
      }
    } @empty { <p class="muted">Esta versão da questão não possui explicação salva.</p> }
  </div>`,
})
export class ExplanationContent {
  text = input<string | null | undefined>('');
  blocks = computed(() => {
    const result: Block[] = [];
    const clean = (text: string): string => text.replace(/\*\*([^*]+)\*\*/g, '$1').trim();
    for (const line of (this.text() ?? '').split(/\r?\n/)) {
      const trimmed = line.trim();
      if (!trimmed) { if (result.at(-1)?.kind === 'paragraph') result.push({ kind: 'paragraph', text: '', items: [] }); continue; }
      const heading = trimmed.match(/^#{1,6}\s+(.+)$/) ?? trimmed.match(/^\*\*([^*]+)\*\*:?$/);
      const bullet = trimmed.match(/^(?:[-*•]|\d+[.)])\s+(.+)$/);
      if (heading) result.push({ kind: 'heading', text: clean(heading[1]), items: [] });
      else if (bullet) {
        if (result.at(-1)?.kind !== 'list') result.push({ kind: 'list', text: '', items: [] });
        result.at(-1)!.items.push(clean(bullet[1]));
      } else if (result.at(-1)?.kind === 'paragraph') {
        const previous = result.at(-1)!; previous.text += (previous.text ? '\n' : '') + clean(trimmed);
      } else result.push({ kind: 'paragraph', text: clean(trimmed), items: [] });
    }
    return result.filter(b => b.kind === 'list' || !!b.text);
  });
}
