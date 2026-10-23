import { Component, inject, output } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Contests } from '../core/contests';
@Component({ selector: 'app-contest-picker', imports: [FormsModule], styleUrl: './contest-picker.css', template: `
  <label class="card contest-picker">
    <span>Concurso</span>
    <select aria-label="Concurso selecionado" [ngModel]="contests.id()" (ngModelChange)="choose($event)">
      @for (contest of contests.items(); track contest.id) {
        <option [value]="contest.id">{{contest.title || contest.fileName}} · {{contest.role}}</option>
      }
      <option value="">Acervo anterior · sem concurso</option>
    </select>
    <small class="muted">Temas, questões e novas sessões ficam separados por concurso.</small>
  </label>` })
export class ContestPicker {
  contests = inject(Contests);
  changed = output<void>();
  choose(id: string): void { this.contests.choose(id); this.changed.emit(); }
}
