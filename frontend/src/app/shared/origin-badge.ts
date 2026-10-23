import { Component, input } from '@angular/core';
import { Origin } from '../core/models';

@Component({
  selector: 'app-origin-badge',
  template: `@switch (origin()) {
    @case ('PreviousExam') { <span class="badge exam-badge" title="Questão de prova anterior, importada com sua fonte e gabarito oficial.">Concurso anterior</span> }
    @case ('AiGenerated') { <span class="badge ai-badge" title="Questão autoral gerada por inteligência artificial.">Gerada por IA</span> }
    @default { <span class="badge">Origem não informada</span> }
  }`,
})
export class OriginBadge { origin = input.required<Origin>(); }
