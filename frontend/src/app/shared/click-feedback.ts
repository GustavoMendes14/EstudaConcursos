import { Directive } from '@angular/core';

@Directive({ selector: '[appClickFeedback]', host: { '(click)': 'feedback($event)' } })
export class ClickFeedback {
  private pulses = new WeakMap<HTMLElement, Animation>();
  feedback(event: MouseEvent): void {
    const button = event.target instanceof Element ? event.target.closest<HTMLElement>('button, a.button') : null;
    if (!button || button.matches(':disabled, [aria-disabled="true"]') || typeof button.animate !== 'function' ||
      (typeof matchMedia === 'function' && matchMedia('(prefers-reduced-motion: reduce)').matches)) return;
    this.pulses.get(button)?.cancel();
    this.pulses.set(button, button.animate([
      { boxShadow: '0 0 0 0 rgba(215, 146, 86, .45)' },
      { boxShadow: '0 0 0 6px rgba(215, 146, 86, .22)', offset: .45 },
      { boxShadow: '0 0 0 12px rgba(215, 146, 86, 0)' },
    ], { duration: 360, easing: 'ease-out' }));
  }
}
