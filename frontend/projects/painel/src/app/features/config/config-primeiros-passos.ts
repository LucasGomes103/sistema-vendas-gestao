import { ChangeDetectionStrategy, Component, computed, inject } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatIconModule } from '@angular/material/icon';
import { MatProgressBarModule } from '@angular/material/progress-bar';
import { Router } from '@angular/router';
import { AssistenteLoja } from '../../core/assistente';
import { ESTILO_BLOCO } from './estilo-bloco';

/** Resumo do assistente de configuração no topo de Configuração, com atalho para abrir o passo a passo de novo. */
@Component({
  selector: 'app-config-primeiros-passos',
  imports: [MatButtonModule, MatIconModule, MatProgressBarModule],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    @if (assistente.valor(); as a) {
      <section class="sv-card bloco">
        <div class="titulo">
          <h2><mat-icon>rocket_launch</mat-icon> Primeiros passos</h2>
          @if (a.prontaParaVender) {
            <span class="sv-selo ok"><mat-icon>check_circle</mat-icon>Pronta para vender</span>
          } @else {
            <span class="sv-selo alerta"><mat-icon>warning</mat-icon>Falta configurar</span>
          }
        </div>
        <p class="ajuda">
          {{ a.resolvidos }} de {{ a.total }} passos resolvidos.
          @if (pendentes().length) {
            Falta: {{ pendentes().join(', ') }}.
          }
        </p>
        <mat-progress-bar mode="determinate" [value]="a.total ? (a.resolvidos / a.total) * 100 : 0" />
        <div class="acoes">
          <button mat-stroked-button type="button" (click)="abrir()"><mat-icon>checklist</mat-icon> Abrir o assistente</button>
        </div>
      </section>
    }
  `,
  styles: [ESTILO_BLOCO, `mat-progress-bar { margin: 4px 0 8px; border-radius: 4px; } .acoes { display: flex; justify-content: flex-end; }`],
})
export class ConfigPrimeirosPassosComponent {
  protected readonly assistente = inject(AssistenteLoja);
  private readonly router = inject(Router);

  protected readonly pendentes = computed(() =>
    (this.assistente.valor()?.passos ?? []).filter((p) => p.disponivel && !p.feito).map((p) => p.titulo.toLowerCase()),
  );

  constructor() {
    void this.assistente.carregar();
  }

  protected async abrir(): Promise<void> {
    if (this.assistente.valor()?.concluido) await this.assistente.reabrir();
    await this.router.navigateByUrl('/primeiros-passos');
  }
}
