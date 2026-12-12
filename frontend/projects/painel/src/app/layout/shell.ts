import { ChangeDetectionStrategy, Component, computed, effect, inject, signal } from '@angular/core';
import { NavigationEnd, Router, RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { toSignal } from '@angular/core/rxjs-interop';
import { filter, map } from 'rxjs';
import { MatButtonModule } from '@angular/material/button';
import { MatIconModule } from '@angular/material/icon';
import { MatDialog } from '@angular/material/dialog';
import { MatMenuModule } from '@angular/material/menu';
import { MatTooltipModule } from '@angular/material/tooltip';
import { Auth } from '../core/auth';
import { SenhaDialog } from '../features/usuarios/senha-dialog';
import { AlertasQuentes } from '../core/alertas';
import { atualizarACada } from '../core/atualizar';
import { SinoAlertas } from './sino-alertas';
import { Termos } from '../core/termos';
import { AssinaturaAtual } from '../core/assinatura';
import { AssistenteLoja } from '../core/assistente';

interface ItemMenu {
  rota: string;
  rotulo: string;
  icone: string;
  /** Só aparece para o dono. */
  dono?: boolean;
  /** Aparece também para o entregador (que só vê estes). */
  entregador?: boolean;
  /** Só aparece para o administrador da plataforma. */
  admin?: boolean;
  /** No celular fica no menu da conta, não na barra inferior (que só cabe 5). */
  foraDaBarra?: boolean;
}

/**
 * Estrutura do painel: trilho de navegação à esquerda no desktop e barra inferior no celular,
 * como nas telas de referência (estoque e conversa se usam em pé, com o polegar).
 */
@Component({
  selector: 'app-shell',
  imports: [RouterOutlet, RouterLink, RouterLinkActive, MatButtonModule, MatIconModule, MatMenuModule, MatTooltipModule, SinoAlertas],
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { '[class.tela-cheia]': 'telaCheia()' },
  templateUrl: './shell.html',
  styleUrl: './shell.scss',
})
export class Shell {
  protected readonly tx = inject(Termos);
  protected readonly auth = inject(Auth);
  private readonly router = inject(Router);
  private readonly dialog = inject(MatDialog);
  private readonly alertas = inject(AlertasQuentes);
  protected readonly assinatura = inject(AssinaturaAtual);
  protected readonly assistente = inject(AssistenteLoja);

  constructor() {
    void this.assinatura.carregar();
    void this.abrirAssistenteSePendente();
    // Entregador não atende conversas: sem alertas de cliente quente, e o painel dele é só a agenda de entregas.
    if (!this.auth.ehEntregador()) {
      void this.alertas.atualizar();
      atualizarACada(8000, () => void this.alertas.atualizar());
    }
    // Depois de configurar algo em outra tela, a faixa e o menu se atualizam na próxima navegação.
    this.router.events.pipe(filter((e) => e instanceof NavigationEnd)).subscribe(() => {
      if (this.assistente.faltaConfigurar()) void this.assistente.carregar();
    });
    effect(() => {
      if (this.auth.ehEntregador() && !this.url().startsWith('/entregas')) void this.router.navigateByUrl('/entregas');
    });
  }

  /** Loja nova: ao abrir o painel, o dono cai no assistente de configuração até concluir ou fechar. */
  private async abrirAssistenteSePendente(): Promise<void> {
    if (!this.auth.ehDono() || this.auth.modoSuporte()) return;
    await this.assistente.carregar();
    if (this.assistente.pendente() && !this.router.url.startsWith('/primeiros-passos') && !this.router.url.startsWith('/config'))
      await this.router.navigateByUrl('/primeiros-passos');
  }

  private readonly url = toSignal(
    this.router.events.pipe(
      filter((e) => e instanceof NavigationEnd),
      map((e) => e.urlAfterRedirects),
    ),
    { initialValue: this.router.url },
  );

  /** Chat aberto no celular ocupa a tela toda, como no WhatsApp. */
  protected readonly telaCheia = computed(() => /^\/conversas\/[^/]+/.test(this.url()));

  private readonly todos: ItemMenu[] = [
    { rota: '/primeiros-passos', rotulo: 'Primeiros passos', icone: 'rocket_launch', dono: true, foraDaBarra: true },
    { rota: '/funil', rotulo: 'Funil', icone: 'view_kanban' },
    { rota: '/conversas', rotulo: 'Conversas', icone: 'chat' },
    { rota: '/pedidos', rotulo: 'Pedidos', icone: 'receipt_long' },
    { rota: '/entregas', rotulo: 'Entregas', icone: 'local_shipping', entregador: true },
    { rota: '/caixa', rotulo: 'Caixa', icone: 'point_of_sale', dono: true, foraDaBarra: true },
    { rota: '/metricas', rotulo: 'Métricas', icone: 'monitoring', dono: true, foraDaBarra: true },
    { rota: '/estoque', rotulo: 'Estoque', icone: 'water' },
    { rota: '/catalogo', rotulo: 'Catálogo', icone: 'set_meal', foraDaBarra: true },
    { rota: '/admin', rotulo: 'Plataforma', icone: 'admin_panel_settings', admin: true, foraDaBarra: true },
  ];

  protected readonly menu = computed(() => {
    // Ícones do estoque e do catálogo seguem o tipo de loja (água e peixe só no aquarismo).
    const icones: Record<string, string> = { '/estoque': this.tx.iconeLocal(), '/catalogo': this.tx.iconeProduto() };
    // Entregas só aparece quando o plano da loja inclui.
    const itens = this.todos
      .filter((i) => i.rota !== '/entregas' || this.assinatura.temEntregas())
      // Primeiros passos só aparece enquanto o assistente está aberto (depois fica em Configuração).
      .filter((i) => i.rota !== '/primeiros-passos' || (this.assistente.faltaConfigurar() && !this.auth.modoSuporte()))
      .map((i) => (icones[i.rota] ? { ...i, icone: icones[i.rota] } : i));
    return this.auth.ehEntregador()
      ? itens.filter((i) => i.entregador)
      : itens.filter((i) => (!i.dono || this.auth.ehDono()) && (!i.admin || this.auth.ehAdmin()));
  });

  protected readonly barra = computed(() => this.menu().filter((i) => !i.foraDaBarra));
  protected readonly noMenuDaConta = computed(() => this.menu().filter((i) => i.foraDaBarra));

  /** Itens que ainda vão entrar, mostrados desabilitados para dar a visão do todo. */
  protected readonly emBreve: ItemMenu[] = [];

  /** Faixa do topo: teste acabando, mensalidade em aberto ou loja bloqueada. */
  protected readonly faixaAssinatura = computed(() => {
    const a = this.assinatura.valor();
    if (!a || this.auth.modoSuporte()) return null;
    const data = (d: string | null) => (d ? new Date(d).toLocaleDateString('pt-BR') : '');
    if (a.situacao === 'Bloqueada')
      return {
        bloqueada: true,
        icone: 'block',
        botao: 'Regularizar',
        texto: 'Mensalidade atrasada: o robô está parado e o painel está só para consulta até o pagamento.',
      };
    if (a.situacao === 'Carencia')
      return {
        bloqueada: false,
        icone: 'warning',
        botao: 'Pagar agora',
        texto: `Mensalidade em aberto. Tudo funciona até ${data(a.bloqueiaEm)}; depois o robô para.`,
      };
    if (a.situacao === 'Teste' && a.testeAte && new Date(a.testeAte).getTime() - Date.now() < 3 * 86_400_000 && a.mpStatus !== 'authorized')
      return { bloqueada: false, icone: 'hourglass_top', botao: 'Assinar', texto: `Seu teste grátis acaba em ${data(a.testeAte)}.` };
    return null;
  });

  /** Faixa do topo enquanto falta configurar a loja (some na própria tela do assistente). */
  protected readonly faixaPrimeirosPassos = computed(() => {
    if (!this.auth.ehDono() || this.auth.modoSuporte() || !this.assistente.faltaConfigurar()) return null;
    if (this.url().startsWith('/primeiros-passos')) return null;
    const v = this.assistente.valor()!;
    const faltam = this.assistente.faltando().map((p) => p.titulo);
    return {
      texto: v.prontaParaVender
        ? `Configuração da loja: ${v.resolvidos} de ${v.total} passos.`
        : `Sua loja ainda não está pronta para vender. Falta: ${faltam.join(', ')}.`,
      botao: 'Continuar configuração',
    };
  });

  protected readonly saindoDoSuporte = signal(false);

  protected async sairDoSuporte(): Promise<void> {
    this.saindoDoSuporte.set(true);
    try {
      await this.auth.sairDoModoSuporte();
    } catch {
      this.saindoDoSuporte.set(false);
    }
  }

  protected trocarSenha(): void {
    this.dialog.open(SenhaDialog, { data: null, width: '420px', maxWidth: '95vw' });
  }

  protected readonly iniciais = computed(() =>
    (this.auth.usuario()?.nome ?? '?')
      .split(' ')
      .filter(Boolean)
      .slice(0, 2)
      .map((p) => p[0].toUpperCase())
      .join(''),
  );

  protected readonly siglaLoja = computed(() =>
    (this.auth.usuario()?.loja ?? 'SV')
      .split(' ')
      .filter(Boolean)
      .slice(0, 2)
      .map((p) => p[0].toUpperCase())
      .join(''),
  );
}
