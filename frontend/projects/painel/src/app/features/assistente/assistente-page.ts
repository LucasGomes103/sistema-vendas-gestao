import { ChangeDetectionStrategy, Component, computed, effect, inject, signal } from '@angular/core';
import { HttpClient, httpResource } from '@angular/common/http';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { MatAutocompleteModule } from '@angular/material/autocomplete';
import { MatButtonModule } from '@angular/material/button';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatProgressBarModule } from '@angular/material/progress-bar';
import { MatSnackBar } from '@angular/material/snack-bar';
import { Router, RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { API, ConfigFunil, DadosLoja, IdPassoAssistente, PassoAssistente, TIPOS_DE_LOJA, mensagemDeErro } from '../../core/api';
import { AssistenteLoja } from '../../core/assistente';
import { Auth } from '../../core/auth';
import { Termos } from '../../core/termos';
import { ConfigCartaoComponent } from '../config/config-cartao';
import { ConfigFreteComponent } from '../config/config-frete';
import { ConfigIAComponent } from '../config/config-ia';
import { ConfigPixComponent } from '../config/config-pix';
import { ConfigWhatsAppComponent } from '../config/config-whatsapp';
import { ConfigWhatsAppOficialComponent } from '../config/config-whatsapp-oficial';

const ICONES: Record<IdPassoAssistente, string> = {
  loja: 'storefront',
  produtos: 'inventory_2',
  whatsapp: 'chat',
  pagamento: 'payments',
  frete: 'local_shipping',
  robo: 'smart_toy',
  simulador: 'science',
};

/**
 * Assistente de configuração: o passo a passo que deixa a loja nova pronta para vender sem suporte.
 * Cada passo reaproveita o bloco da tela de Configuração; o checklist se marca sozinho pelo que a loja já tem.
 */
@Component({
  selector: 'app-assistente-page',
  imports: [
    ReactiveFormsModule, RouterLink, MatAutocompleteModule, MatButtonModule, MatFormFieldModule, MatIconModule, MatInputModule,
    MatProgressBarModule, ConfigWhatsAppOficialComponent, ConfigWhatsAppComponent, ConfigPixComponent, ConfigCartaoComponent,
    ConfigFreteComponent, ConfigIAComponent,
  ],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './assistente-page.html',
  styleUrl: './assistente-page.scss',
})
export class AssistentePage {
  private readonly http = inject(HttpClient);
  private readonly snack = inject(MatSnackBar);
  private readonly router = inject(Router);
  private readonly auth = inject(Auth);
  protected readonly tx = inject(Termos);
  protected readonly assistente = inject(AssistenteLoja);
  protected readonly icones = ICONES;
  protected readonly tiposSugeridos = TIPOS_DE_LOJA;

  /** Passos que o plano tem, na ordem. */
  protected readonly passos = computed<PassoAssistente[]>(() => (this.assistente.valor()?.passos ?? []).filter((p) => p.disponivel));
  protected readonly atual = signal<IdPassoAssistente>('loja');
  protected readonly passo = computed(() => this.passos().find((p) => p.id === this.atual()) ?? null);
  protected readonly indice = computed(() => this.passos().findIndex((p) => p.id === this.atual()));
  protected readonly ultimo = computed(() => this.indice() === this.passos().length - 1);
  protected readonly porcentagem = computed(() => {
    const a = this.assistente.valor();
    return a && a.total > 0 ? (a.resolvidos / a.total) * 100 : 0;
  });
  protected readonly ocupado = signal(false);

  // Passo "Dados da loja".
  protected readonly dados = httpResource<DadosLoja>(() => `${API}/config/loja`);
  protected readonly formLoja = inject(FormBuilder).nonNullable.group({
    nome: ['', [Validators.required, Validators.minLength(2), Validators.maxLength(120)]],
    segmento: ['', [Validators.required, Validators.minLength(2), Validators.maxLength(60)]],
    horarioInicio: ['09:00', Validators.required],
    horarioFim: ['18:00', Validators.required],
  });

  // Passo "Produtos": um por vez ou colando da planilha.
  protected readonly modoPlanilha = signal(false);
  protected readonly planilha = signal('');
  protected readonly errosProdutos = signal<{ linha: number; erro: string }[]>([]);
  protected readonly adicionados = signal<string[]>([]);
  protected readonly formProduto = inject(FormBuilder).nonNullable.group({
    nome: ['', [Validators.required, Validators.maxLength(120)]],
    preco: [null as number | null, [Validators.required, Validators.min(0)]],
    quantidade: [1, [Validators.required, Validators.min(0), Validators.max(100000)]],
  });

  // Passo "Robô": respostas prontas e follow-ups (o resto do funil fica em Configuração).
  protected readonly funil = httpResource<ConfigFunil>(() => `${API}/config/funil`);
  protected readonly formRobo = inject(FormBuilder).nonNullable.group({
    textoFrete: ['', Validators.required],
    textoChamarVendedor: ['', Validators.required],
    textoFollowup1: ['', Validators.required],
    textoFollowup2: ['', Validators.required],
  });

  constructor() {
    effect(() => {
      const d = this.dados.value();
      if (d) this.formLoja.reset({ nome: d.nome, segmento: d.segmento ?? '', horarioInicio: d.horarioInicio, horarioFim: d.horarioFim });
    });
    effect(() => {
      const f = this.funil.value();
      if (f) this.formRobo.reset(f);
    });
    void this.iniciar();
  }

  /** Abre no primeiro passo que falta. */
  private async iniciar(): Promise<void> {
    const a = await this.assistente.carregar();
    const pendente = a?.passos.find((p) => p.disponivel && !p.feito && !p.pulado);
    if (pendente) this.atual.set(pendente.id);
  }

  protected ir(id: IdPassoAssistente): void {
    this.atual.set(id);
    void this.assistente.carregar();
    window.scrollTo({ top: 0, behavior: 'smooth' });
    // No celular a lista de passos rola de lado: mostra o passo aberto.
    setTimeout(() => document.querySelector('.lista .item.ativo')?.scrollIntoView({ block: 'nearest', inline: 'center', behavior: 'smooth' }));
  }

  protected voltar(): void {
    const i = this.indice();
    if (i > 0) this.ir(this.passos()[i - 1].id);
  }

  /** Vai para o próximo passo (ou fecha no último), conferindo o checklist de novo. */
  protected async avancar(): Promise<void> {
    if (this.ultimo()) {
      await this.concluir();
      return;
    }
    // Pula os passos que já ficaram prontos sozinhos.
    const depois = this.passos().slice(this.indice() + 1);
    this.ir((depois.find((p) => !p.feito && !p.pulado) ?? depois[0]).id);
  }

  protected async conferir(): Promise<void> {
    await this.assistente.carregar();
    const p = this.passo();
    this.snack.open(p?.feito ? 'Tudo certo neste passo.' : 'Este passo ainda não está pronto.', undefined, { duration: 3000 });
  }

  protected async pular(): Promise<void> {
    await this.acao(async () => {
      await this.assistente.pular(this.atual());
      await this.avancar();
    });
  }

  protected async desfazerPulo(): Promise<void> {
    await this.acao(() => this.assistente.pular(this.atual(), false));
  }

  protected async salvarLoja(): Promise<void> {
    if (this.formLoja.invalid) {
      this.formLoja.markAllAsTouched();
      return;
    }
    await this.acao(async () => {
      await firstValueFrom(this.http.put<DadosLoja>(`${API}/config/loja`, this.formLoja.getRawValue()));
      // Nome e tipo de loja mudam o menu e as palavras do painel (produto/local ou espécie/tanque).
      await this.auth.recarregar();
      await this.assistente.carregar();
      await this.avancar();
    });
  }

  protected async adicionarProdutos(): Promise<void> {
    const planilha = this.modoPlanilha();
    if (!planilha && this.formProduto.invalid) {
      this.formProduto.markAllAsTouched();
      return;
    }
    const v = this.formProduto.getRawValue();
    const corpo = planilha
      ? { planilha: this.planilha() }
      : { itens: [{ nome: v.nome.trim(), preco: Number(v.preco), quantidade: Number(v.quantidade) }] };
    this.ocupado.set(true);
    this.errosProdutos.set([]);
    try {
      const r = await firstValueFrom(this.http.post<{ criados: number; comEstoque: number }>(`${API}/config/assistente/produtos`, corpo));
      if (planilha) {
        this.planilha.set('');
        this.snack.open(`${r.criados} cadastrados e ${r.comEstoque} com estoque.`, undefined, { duration: 4000 });
      } else {
        this.adicionados.update((l) => [...l, `${v.nome.trim()} (${v.quantidade})`]);
        this.formProduto.reset({ nome: '', preco: null, quantidade: 1 });
      }
      await this.assistente.carregar();
    } catch (e) {
      const erros = (e as { error?: { erros?: { linha: number; erro: string }[] } }).error?.erros;
      if (erros?.length) this.errosProdutos.set(erros);
      else this.snack.open(mensagemDeErro(e), 'OK', { duration: 6000 });
    } finally {
      this.ocupado.set(false);
    }
  }

  protected async salvarRobo(): Promise<void> {
    const f = this.funil.value();
    if (this.formRobo.invalid || !f) {
      this.formRobo.markAllAsTouched();
      return;
    }
    await this.acao(async () => {
      if (this.formRobo.dirty) await firstValueFrom(this.http.put(`${API}/config/funil`, { ...f, ...this.formRobo.getRawValue() }));
      await this.assistente.confirmar('robo');
      await this.avancar();
    });
  }

  protected async concluir(): Promise<void> {
    await this.acao(async () => {
      await this.assistente.concluir();
      const pronta = this.assistente.valor()?.prontaParaVender;
      this.snack.open(
        pronta ? 'Loja pronta para vender!' : 'Assistente fechado. Enquanto faltar algo para vender, a faixa no topo leva de volta para ele.',
        'OK',
        { duration: 6000 },
      );
      await this.router.navigateByUrl(pronta ? '/conversas' : '/config');
    });
  }

  private async acao(f: () => Promise<void>): Promise<void> {
    this.ocupado.set(true);
    try {
      await f();
    } catch (e) {
      this.snack.open(mensagemDeErro(e), 'OK', { duration: 6000 });
    } finally {
      this.ocupado.set(false);
    }
  }
}
