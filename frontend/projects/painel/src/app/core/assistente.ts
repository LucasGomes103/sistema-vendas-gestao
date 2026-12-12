import { HttpClient } from '@angular/common/http';
import { Injectable, computed, inject, signal } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { API, Assistente, IdPassoAssistente } from './api';

/** Checklist do assistente de configuração da loja (só o dono). Carregado pelo Shell e pela tela do assistente. */
@Injectable({ providedIn: 'root' })
export class AssistenteLoja {
  private readonly http = inject(HttpClient);
  private readonly _valor = signal<Assistente | null>(null);

  readonly valor = this._valor.asReadonly();
  /** Assistente ainda aberto: o Shell leva o dono para ele ao abrir o painel. */
  readonly pendente = computed(() => this._valor()?.concluido === false);
  /**
   * Falta configurar: o menu mostra "Primeiros passos" e todas as telas mostram a faixa do topo. Vale enquanto o
   * assistente está aberto ou a loja ainda não está pronta para vender (mesmo depois de fechar o assistente).
   */
  readonly faltaConfigurar = computed(() => {
    const v = this._valor();
    return !!v && (!v.concluido || !v.prontaParaVender);
  });
  /** O que falta para a faixa do topo: os necessários para vender enquanto não está pronta; depois, o resto. */
  readonly faltando = computed(() => {
    const v = this._valor();
    return (v?.passos ?? []).filter((p) => p.disponivel && !p.feito && (v!.prontaParaVender || p.obrigatorio));
  });

  async carregar(): Promise<Assistente | null> {
    try {
      this._valor.set(await firstValueFrom(this.http.get<Assistente>(`${API}/config/assistente`)));
    } catch {
      /* sem o checklist o painel segue normal */
    }
    return this._valor();
  }

  async confirmar(passo: IdPassoAssistente): Promise<void> {
    this._valor.set(await firstValueFrom(this.http.post<Assistente>(`${API}/config/assistente/${passo}/confirmar`, {})));
  }

  async pular(passo: IdPassoAssistente, pular = true): Promise<void> {
    this._valor.set(await firstValueFrom(this.http.post<Assistente>(`${API}/config/assistente/${passo}/pular`, { pular })));
  }

  async concluir(): Promise<void> {
    this._valor.set(await firstValueFrom(this.http.post<Assistente>(`${API}/config/assistente/concluir`, {})));
  }

  async reabrir(): Promise<void> {
    this._valor.set(await firstValueFrom(this.http.post<Assistente>(`${API}/config/assistente/reabrir`, {})));
  }
}
