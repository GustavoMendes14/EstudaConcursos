import { Component, input } from '@angular/core';
import { Job } from '../core/models';

@Component({ selector: 'app-generation-diagnostics', template: `
  @if (result(); as data) {
    @if (data.rejectionReasons?.length || data.performance) {
      <details class="job-error-details">
        <summary>Revisão das questões e uso da IA</summary>
        @if (data.rejectionReasons?.length) {
          <h4>Motivos das rejeições</h4>
          <ul>@for (reason of data.rejectionReasons; track reason.code) {
            <li><strong>{{reason.count}}</strong> · {{reason.message}}</li>
          }</ul>
        }
        @if (data.stopReason === 'no_progress') {
          <p>As tentativas automáticas foram encerradas após duas rodadas sem novas aprovações. Confira os motivos antes de solicitar outra geração.</p>
        }
        @if (data.performance; as performance) {
          <dl>
            <dt>Chamadas de geração</dt><dd>{{performance.generationCalls}}</dd>
            <dt>Chamadas de revisão em bloco</dt><dd>{{performance.reviewCalls}}</dd>
            <dt>Tempo aguardando a IA</dt><dd>{{((performance.generationMilliseconds + performance.reviewMilliseconds) / 1000).toFixed(1)}} s</dd>
          </dl>
          <small class="muted">Inclui tentativas registradas deste processamento. O tempo medido e a quantidade de chamadas não representam o consumo de tokens ou a cobrança do provedor.</small>
        }
      </details>
    }
  }
` })
export class GenerationDiagnostics {
  result = input<Job['result']>(null);
}
