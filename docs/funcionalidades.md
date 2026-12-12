# Funcionalidades por fase

Registro do que já foi entregue, em que PR, e como usar. Atualizado a cada PR que muda o comportamento do sistema.

O sistema atual é um **projeto teste**: serve para validar o fluxo com a ECS Fish antes da versão de produção definitiva.

## Onde está publicado

| Parte | Endereço | Deploy |
| --- | --- | --- |
| Site (início, privacidade, termos) | https://lagchat.com.br | Cloudflare Pages (`frontend/site`), estático |
| Painel | https://lagchat.com.br/painel | Cloudflare Pages, automático a cada push na `main` |
| Vitrine | https://lagchat.com.br/ecsfish | Cloudflare Pages |
| API + ponte do WhatsApp | https://sistema-vendas-api-0x0l.onrender.com | Render (plano grátis), automático a cada push na `main` |
| Banco | Supabase (PostgreSQL, East US) | migrações aplicadas sozinhas quando a API sobe |

Domínio `lagchat.com.br` registrado em 12/12/2026; configuração em [docs/producao/dominio.md](producao/dominio.md).
O endereço antigo `sistema-vendas-gestao.pages.dev` continua funcionando.

Toda mudança entra por pull request; o merge na `main` publica.

## Roteiro

| Fase | Conteúdo | Situação |
| --- | --- | --- |
| 0 | Gerenciamento de usuários | Pronta |
| 1 | Robô vendedor: frete, reserva, fotos, alerta de cliente quente, kanban ao vivo | Pronta |
| 2 | Pedidos, Pix com chave comum, caixa e entregas | Pronta |
| 3 | Métricas e relatórios | Pronta |
| 4 | Itens restantes do plano em [iniciacao](iniciacao) | A fazer |

## Base (antes das fases)

- Multi-loja: toda entidade tem `loja_id`, com filtro global no EF Core.
- Login por cookie com papéis Dono, Vendedor e Entregador.
- Catálogo de espécies e estoque por tanque (lotes, baixa, transferência, ajuste, quarentena). O estoque é a fonte:
  espécie e tanque podem ser cadastrados na entrada de lote, e catálogo e vitrine só mostram o que tem saldo.
- Vitrine pública em `/{loja}` com o botão "Pedir pelo WhatsApp", que monta o pedido em texto.
- Conversas do WhatsApp pela Meta (Cloud API) ou pela ponte por QR code (`whatsapp-local`), com lista de números
  permitidos em **Configuração → WhatsApp**.
- Robô de atendimento com Gemini (camada grátis) ou, sem chave, por regras.
- Funil (kanban) com regras de tempo e horário comercial.

## Fase 0: usuários

**PR #1, #2.** Menu da conta → **Usuários** (só o dono): criar, editar nome, e-mail e papel, bloquear, definir senha
nova e excluir. Cada um troca a própria senha em "Trocar minha senha". A loja nunca fica sem um dono ativo; quem é
excluído, bloqueado ou tem a senha trocada perde a sessão em até 1 minuto.

## Fase 1: robô vendedor

### Frete por km a partir da loja (PR #10, #11, #12)

Substitui o frete por faixa de CEP do PR #3 (a tabela `zona_entrega` ficou sem uso).

**Configuração → Frete por km**:

- **CEP de onde sai a entrega** (a loja). Ao salvar, o sistema mostra o endereço que achou para ele.
- **Taxa base** e até quantos km ela cobre (ex.: R$ 10 até 2 km).
- **Valor por km** depois disso (ex.: R$ 2/km).
- **Atendo até X km**: acima disso o robô não dá preço, diz que um atendente vai ver a entrega e chama o vendedor.
- Prazo em dias úteis e o botão de ligar e desligar.
- Campo para testar um CEP: mostra o endereço achado, a distância, se veio da rota de carro e o valor.

Conta: `taxa base + (km − km inclusos) × valor por km`, com a distância arredondada para cima de 0,1 em 0,1 km.
Exemplo com R$ 10 até 2 km e R$ 2/km: 10,5 km dá 10 + 8,5 × 2 = **R$ 27,00**.

Como a distância é medida (tudo grátis, sem chave):

1. A **BrasilAPI** dá a rua, o bairro e a cidade do CEP.
2. O **Nominatim (OpenStreetMap)** acha o ponto da rua; se não achar, o do bairro. A coordenada da BrasilAPI só entra
   como último recurso.
3. Um ponto a menos de 300 m do centro da cidade é recusado (é o "chute" dos serviços quando não sabem o CEP). Nesse caso
   o CEP conta como não achado e o robô chama o atendente.
4. A distância é a **rota de carro** do OSRM; se ele não responder, linha reta × 1,3.
5. Cada CEP achado fica guardado na tabela `local_cep`, então só a primeira consulta sai para a internet.

A distância de carro costuma ser diferente da que um aplicativo de mapa mostra, porque a rota escolhida pode ser outra.

**No atendimento**: quando o robô pede o CEP, ele continua na conversa até o cliente mandar. Então responde o frete e
passa a conversa para o vendedor (robô pausado). Enquanto espera, a conversa mostra "O robô está esperando o CEP para
dar o frete" e o botão **Assumir conversa**.

### Reserva de 24 h (PR #5)

- Quando chega um pedido montado na vitrine, ou o cliente pede para reservar, o sistema separa as quantidades por 24 h,
  dos lotes mais antigos primeiro, e o robô confirma o que separou e o que faltou.
- Enquanto a reserva está ativa, essas unidades não aparecem na vitrine nem para o robô.
- Na conversa: **Confirmar venda** (registra a venda, card vai para Pago) ou **Cancelar** (o peixe volta).
- Reserva vencida volta ao estoque sozinha; se o card estava em "Aguardando pagamento", vai para Perdido.

### Fotos das espécies (PR #6)

Botão de câmera no card da espécie (só o dono). A foto é reduzida no navegador (lado maior de 1000 px) e guardada no
próprio banco (tabela `arquivo_foto`), sem custo de armazenamento. Aceita JPG, PNG e WebP até 1,5 MB.

### Cliente quente sem dono e kanban (PR #7)

- "Sem dono" é o cliente que pediu vendedor e que ninguém assumiu nem respondeu.
- **15 min**: o painel avisa de novo. **1 h**: aviso urgente ao dono e mensagem ao cliente ("um atendente fala com você
  em instantes"), uma vez só e dentro da janela de 24 h.
- **Sino** no menu com a contagem, bipe, aviso na tela e notificação do navegador.
- O kanban atualiza a cada 5 s.

### Simulador (PR #4, #9)

Em **Conversas → Simular cliente chegando**, inclusive no painel publicado. O botão **Pedido pelo catálogo** monta o
mesmo texto da vitrine, para testar vitrine → robô → reserva → frete sem WhatsApp. As respostas do simulador nunca saem
pelo WhatsApp. Para desligar: `Simulador__Habilitado=false` no Render.

## Fase 2: pedidos, Pix, caixa e entregas

### Pedidos e Pix com a chave da loja (PR #14)

Tudo sem custo: não há provedor de pagamento. O sistema gera o **Pix copia e cola** (o mesmo código que vira QR code)
com a chave comum da loja, o valor do pedido e o número do pedido como identificador.

**Configuração → Pix da loja** (só o dono): chave (CPF, CNPJ, celular com +55, e-mail ou aleatória), nome de quem
recebe (até 25 letras) e cidade (até 15). Ao salvar, o sistema mostra como leu a chave.

**Na conversa**, a reserva de 24 h ganha o botão **Gerar pedido**:

- Entrega ou retirada na loja. Para entrega, o CEP vem do que o cliente mandou na conversa e o frete por km já vem
  calculado quando a loja usa o frete por km; o vendedor pode corrigir. Endereço é obrigatório para entrega.
- Com a opção marcada, o pedido vai para o cliente em duas mensagens: o resumo (itens, frete, total, até quando o peixe
  fica separado) e o código Pix sozinho, para ele copiar com um toque.
- O card vai para **Aguardando pagamento** e o peixe continua reservado.

Depois disso o pedido aparece no lugar da reserva, com **Confirmar pagamento**, **Enviar Pix** (reenviar), copiar o
código e cancelar.

- Quando o cliente escreve "paguei", "segue o comprovante", "fiz o Pix" ou manda foto ou PDF, o pedido vai para
  **Conferir pagamento**, o card também, e o vendedor recebe o aviso de cliente quente (sino, 15 min, 1 h).
- Não há aviso automático de Pix pago: **a confirmação é sempre manual**. A cobrança já pede o comprovante, e o robô
  responde sozinho: se o cliente só escreveu "paguei", pede o comprovante (print ou PDF); quando chega a foto ou o PDF,
  diz que recebeu e que um atendente vai conferir. Essa resposta sai uma vez só por pedido.
- **Confirmar pagamento**: escolhe Pix, dinheiro ou cartão. O peixe sai do estoque (a reserva vira venda), o card vai
  para **Pago** e, se marcado, o cliente recebe "Pagamento do pedido #N confirmado".
- **Cancelar**: o peixe volta ao estoque e o card vai para Perdido ("desistiu").
- Reserva que vence (24 h), é cancelada ou trocada por outra cancela o pedido dela junto.
- Fora da janela de 24 h do WhatsApp a mensagem não sai (regra da Meta); o painel avisa e o código pode ser copiado.

Com pedido, a venda é confirmada pelo pagamento do pedido; o antigo "Confirmar venda" da reserva deu lugar ao
"Gerar pedido".

**Menu → Pedidos**: contagem do que está para conferir e aguardando, valor em aberto e a lista com filtros
(em aberto, pagos, cancelados, todos). Atualiza a cada 10 s.

### Caixa do dia (PR #15)

**Menu → Caixa** (só o dono).

- Todo pedido pago entra sozinho como **Venda**, no dia do pagamento (fuso da loja) e na forma em que foi pago. Os
  pedidos pagos antes do caixa existir entraram na migração.
- **Despesa** (compra de peixes, ração e insumos, energia e água, aluguel, embalagem e entrega, manutenção, outras) e
  **Entrada** (venda no balcão, outras), com Pix, dinheiro ou cartão.
- Totais do dia: entradas, saídas, saldo, dinheiro que deveria estar na gaveta e saldo por forma.
- **Fechar o caixa do dia**: informa o dinheiro contado e o sistema mostra sobra ou falta. Dia fechado não aceita
  lançamento manual nem exclusão; venda paga continua entrando e o painel avisa. Dá para **Reabrir**.
- Setas para ver os dias anteriores.

### Entregas e retiradas

**Menu → Entregas** (equipe e entregador). Todo pedido pago entra na agenda como "a agendar" (os pagos antes da
agenda existir entraram na migração).

- Grupos: a agendar, atrasadas, hoje, próximos dias e as feitas nos últimos 7 dias. Atualiza a cada 15 s.
- **Agendar / Remarcar**: dia, horário (texto livre, com atalhos como "14h às 18h") e, para entrega, quem leva.
  O cliente recebe "A entrega do pedido #N ficou para..." no WhatsApp.
- **Saiu para entrega**: o cliente recebe o aviso com a dica de aclimatação (saquinho boiando 20 min).
- **Entregue / Retirado**: o card vai para **Entregue** e o cliente recebe o agradecimento.
- Endereço abre no Google Maps; telefone liga direto.
- Fora da janela de 24 h o aviso ao cliente não sai e o painel diz isso.

**Entregador**: entra direto em Entregas e só vê as entregas (não retiradas) de hoje ou atrasadas que são dele ou
estão sem ninguém. Pode marcar saída e entrega; não agenda. Não vê conversas nem os alertas de cliente quente.

No celular a barra inferior tem Funil, Conversas, Pedidos, Entregas e Estoque; Caixa e Catálogo ficam no menu da conta.

## Fase 3: métricas e relatórios

**Menu → Métricas** (só o dono). Período: 7 dias, 30 dias, este mês, mês anterior, 90 dias ou datas escolhidas (até
um ano). Os números comparam com o período anterior de mesmo tamanho.

- **Resumo**: conversas novas, vendas pagas, conversão (vendas ÷ conversas), receita, ticket médio, peixes vendidos e
  pedidos cancelados.
- **Receita no tempo**: por dia até 31 dias, por semana até ~4 meses, por mês acima disso. Passe o mouse na coluna para
  ver valor e pedidos.
- **Funil das conversas novas**: quantas chegaram a robô atendeu, quente, recebeu o Pix, pago e entregue (sai do
  histórico de etapas dos cards).
- **Motivos de perda**, **de onde vieram as vendas** (pedido pela vitrine, recuperada por follow-up, atendimento
  direto) e **formas de pagamento**.
- **Mais vendidos e margem por espécie**: receita, custo e margem. O custo vem do lote de onde o peixe saiu; se algum
  lote não tem custo cadastrado, a margem fica em branco.
- **Giro do estoque por tanque**: saldo no início, entradas, vendidos, mortes, giro (vendidos ÷ estoque médio) e o
  saldo de hoje.
- **Mortalidade por fornecedor**: dos lotes recebidos no período, quanto morreu até hoje, e as mortes por espécie.
- **Caixa do período** (entradas, saídas, despesas por categoria, sobra ou falta na gaveta) e **entregas** (feitas,
  retiradas, tempo médio do pagamento à entrega, em aberto e atrasadas).

Conversas e pedidos do simulador ficam de fora; a opção **Incluir simulações** traz de volta. Estoque e caixa sempre
mostram tudo o que foi lançado.

**Exportar** baixa planilhas CSV que abrem direto no Excel (separador ";", vírgula decimal): pedidos pagos, vendas por
período, espécies, estoque por tanque, mortalidade por fornecedor e lançamentos do caixa. A API é
`GET /api/v1/metricas?de=&ate=` e `GET /api/v1/metricas/exportar/{relatorio}?de=&ate=`.

Ficou de fora: custo do WhatsApp (a ponte por QR não cobra; volta quando usar a API oficial da Meta).

## Cartão pelo Mercado Pago

Opcional e sem mensalidade: o Mercado Pago cobra uma taxa por venda no cartão. Liga sozinho quando a variável
`MercadoPago__AccessToken` existe no Render; sem ela, tudo segue só com Pix, como antes.

- Ao criar o pedido (ou tocar em **Enviar cobrança**), o sistema cria uma order do **Checkout Pro** (API de Orders,
  `POST /v1/orders`) com o total do pedido e manda o `checkout_url`. A cobrança no WhatsApp passa a oferecer as duas formas: o Pix copia e cola (comprovante e confirmação
  manual, sem mudança) e o link do cartão de crédito (até 12 parcelas) ou débito. Boleto e o Pix do Mercado Pago
  ficam fora do link: o Pix continua pela chave da loja, sem taxa.
- O link vence junto com a reserva de 24 h. **Reenviar cobrança** sempre gera um link novo (o do Mercado Pago não aceita outra tentativa
  depois de uma que falhou). Se um link antigo for pago depois do pedido já estar pago, o vendedor é chamado para estornar.
- Quando o cliente paga pelo link, o Mercado Pago avisa a API em `POST /api/v1/webhooks/mercadopago` (evento **Order**,
  cadastrado no painel do Mercado Pago em Configuração de webhooks). A API busca a order com o próprio token (o aviso
  sozinho não confirma nada) e, com status `processed` e o valor certo,
  confirma o pedido sozinho: o peixe sai do estoque, entra no caixa como **Cartão**, o card vai para **Pago**, entra
  na agenda de entregas e o cliente recebe a confirmação. Aviso repetido é ignorado.
- Se o pagamento chega depois que a reserva venceu (ou o valor não bate), o estoque não é mexido: o pedido vai para
  **Conferir pagamento** e o vendedor é chamado para separar de novo ou estornar no Mercado Pago.
- No pedido, o ícone de cartão copia o link; pedido pago assim mostra "Mercado Pago, confirmado sozinho".
- **Configuração → Cartão (Mercado Pago)** mostra se está ligado, se está em modo de teste e o endereço do aviso.
- O robô (Gemini) passa a dizer que a loja aceita Pix e cartão, sem mandar link por conta própria.

**Por loja (SaaS fase 1):** cada loja usa o Mercado Pago dela. O dono cola o Access Token e a assinatura secreta
em **Configuração → Cartão**; o servidor guarda cifrado (tabela `credencial_loja`, chave `Plataforma__ChaveMestra`) e
nunca devolve o token, só o final dele. O aviso de pagamento acha a loja pelo pedido que guardou a order e busca a order
com o token dessa loja; order que aponta para pedido de outra loja é ignorada. As variáveis abaixo valem só para a
loja original (a mais antiga do banco, a ECS Fish), que segue funcionando sem mudar nada. Uma loja nova sem token
próprio fica sem cartão, nunca com o token do servidor.

Variáveis no Render (só a loja original): `MercadoPago__AccessToken`, `MercadoPago__WebhookSecret` (assinatura secreta dos
avisos; com ela, aviso com assinatura errada é recusado), `MercadoPago__ModoTeste=true` enquanto usar a conta de
teste (só muda o selo no painel). O endereço público vem do `RENDER_EXTERNAL_URL`, que o Render preenche sozinho
(ou `MercadoPago__UrlPublicaApi`); serve só para o painel mostrar a URL a cadastrar no Mercado Pago.

## WhatsApp oficial por loja (SaaS fase 1)

- **Configuração → WhatsApp oficial (Meta)**, só o dono: Phone Number ID e token de acesso da conta do WhatsApp da
  loja. Antes de salvar, o sistema pergunta à Meta se o token enxerga o número; o token fica cifrado em
  `credencial_loja` e o painel só mostra o final dele.
- Um número só pode estar ligado a uma loja (índice único em `loja.phone_number_id`), senão as mensagens dele
  iriam para a loja errada.
- Envio: a loja da ponte por QR (`WhatsApp__Local__LojaSlug`, quando `WhatsApp__Provedor=Local`) continua saindo
  pela ponte; todas as outras saem pela Cloud API com o token delas, ou ficam simuladas sem token. A ponte da ECS Fish
  nunca envia mensagem de outra loja. `WhatsApp__AccessToken` no Render vale só para a loja original.
- Na fase 2 isto vira o botão "Conectar WhatsApp" (Embedded Signup da Meta).

## Cadastro de loja pelo site (SaaS fase 1)

- `/painel/cadastro` (link "Cadastre a sua loja" na tela de entrar): nome da loja, endereço da vitrine (sugerido a
  partir do nome e conferido na hora), tipo de loja, nome do dono, e-mail, senha e aceite dos termos.
- A loja nasce **aguardando confirmação**. O dono recebe um e-mail com um link que vale 48 h; ao abrir, a loja fica
  ativa e ele já entra no painel. Antes disso o login responde "Confirme o seu e-mail", com o botão de reenviar o link.
- Endereço da vitrine único e com palavras reservadas (painel, api, admin, termos...); e-mail único entre todas as lojas.
- A loja nova começa vazia: não vê nada das outras (coberto pelos testes de isolamento).
- E-mail por SMTP (Gmail com senha de app, grátis). Sem SMTP configurado, o link vai para o log do Render.

## Administrador da plataforma (SaaS fase 1)

- Quem tem o e-mail em `Plataforma__Admins` (no Render, separados por vírgula) vê **Plataforma** no menu lateral
  (`/painel/admin`), com três abas: Visão geral, Lojas e Auditoria.
- **Visão geral** (7, 30 ou 90 dias): lojas ativas, novas, em uso, paradas (ativas sem ninguém entrar há 7+ dias),
  aguardando e-mail e suspensas; conversas, mensagens recebidas, respostas do robô, pedidos e vendido; tokens e
  chamadas de IA e falhas (IA que caiu para as regras e mensagens que não foram enviadas); gráfico por dia; lojas que
  mais usam; saúde (chave do Gemini, SMTP, chave mestra, quantas lojas têm WhatsApp e Mercado Pago próprios).
- **Uso de IA por loja**: cada resposta do robô soma, na tabela `uso_ia` (loja e dia de Brasília), as chamadas ao
  Gemini e os tokens de entrada e saída (`usageMetadata`). Base para os limites por plano.
- **Último acesso**: gravado no login e enquanto a sessão está em uso (no máximo a cada 5 minutos).
- **Detalhe da loja**: números dos 30 dias, gráfico por dia, configuração (WhatsApp, cartão, Pix, frete, horário),
  equipe com último acesso de cada um e o que o suporte fez na loja.
- **Ver como a loja (modo suporte)**: o administrador abre o painel da loja como o dono vê, **só leitura**. Uma faixa
  no topo avisa e tem o botão para voltar. A API recusa tudo que não for leitura (403 `modo_suporte`) em qualquer
  rota, e abrir uma conversa não a marca como lida. Entrar e sair ficam na auditoria.
- **Auditoria** (`auditoria_admin`): editar, suspender, ativar, excluir, entrar e sair do modo suporte, com quem,
  quando e o detalhe. Não tem `loja_id`, então fica mesmo depois que a loja é excluída.
- Lista todas as lojas com status, dono, tipo, e números dos últimos 30 dias (conversas, pedidos, vendido), produtos,
  usuários, última mensagem e se WhatsApp e Mercado Pago são próprios. Só números: não abre conversa nem cliente.
- **Suspender** (com motivo): ninguém da loja entra, quem está dentro sai em até 1 minuto, a vitrine sai do ar e as
  mensagens que chegam são ignoradas. **Reativar** devolve tudo, sem perder nada. **Ativar sem e-mail** libera uma
  loja cujo e-mail de confirmação não chegou. O administrador não suspende a própria loja.
- **Editar**: nome, endereço da vitrine (o link antigo para de funcionar), tipo de loja e nome/e-mail de login do dono
  (endereço e e-mail não podem repetir os de outra loja ou usuário).
- **Excluir**: apaga a loja e todas as linhas dela (produtos, estoque, conversas, clientes, pedidos, caixa, usuários,
  credenciais), numa transação só. Pede para digitar o endereço da loja. Não aparece para a própria loja do
  administrador nem para a loja original (a que usa as chaves do servidor, a ECS Fish), e a API também recusa.

## Equipe: quem atendeu e quem vendeu

- **Responsável pela conversa:** quem assume ou responde primeiro fica com a conversa e segue o atendimento. Todos veem
  todas as conversas, mas os outros vendedores só acompanham (o campo de mensagem fica bloqueado e aparece "Conversa com
  Ana"). O dono pode responder em qualquer conversa sem tirar o responsável.
- **Transferir (só o dono):** menu ⋮ da conversa → Transferir atendimento. Passa para outra pessoa (os pedidos em aberto
  vão junto) ou deixa sem responsável, e a conversa volta a ser cliente quente sem dono. "Assumir eu" passa para o dono.
  Devolver ao robô também tira o responsável. Quem é bloqueado, excluído ou vira entregador deixa as conversas livres.
- **Autor de cada mensagem:** as mensagens da equipe mostram o nome de quem enviou. Na lista, filtros Todas, Minhas e
  Sem responsável; no funil, o card mostra com quem está.
- **Vendedor do pedido:** o pedido fica com o responsável da conversa (ou com quem criou). O card do pedido mostra o
  vendedor, quem fez o pedido e quem confirmou o pagamento.
- **Métricas:** quadro "Por vendedor" (conversas atendidas, mensagens, vendas pagas, receita, ticket médio, cancelados e
  conversas abertas com a pessoa agora), filtro por vendedor no topo e o relatório CSV "Desempenho por vendedor". Com o
  filtro, vendas, funil e perdas mostram só o que é da pessoa; estoque, caixa e entregas continuam da loja toda.
- Na migração, pedidos antigos ficaram com quem os criou e conversas pausadas com quem respondeu por último.

## Pendências conhecidas

Para a ida à produção (custos, variáveis, segurança, LGPD), ver [producao/checklist.md](producao/checklist.md).

- Fase 2 sem: aviso automático de Pix pago (dá para fazer pelo Mercado Pago, se quiser, com taxa por Pix), lembrete de pagamento em 12 h e mensagens fora da
  janela de 24 h (exigem modelos aprovados na Meta), alerta de entrega atrasada há 48 h e QR code na tela.

- Trocar a senha do banco do Supabase (vazou no chat) e atualizar `ConnectionStrings__Banco` no Render.
- Gerar tokens novos da Meta quando for usá-la.
- Trocar o login `dono@demo.local` em produção (pela tela Usuários).
- O Supabase grátis pausa após dias sem uso; recomendado um monitor externo chamando `/health` a cada 5 min.

## Qualquer segmento (SaaS fase 4)

- O **tipo de loja** (escolhido no cadastro ou editado pelo administrador) define as palavras do sistema. Se o tipo
  fala de aquário ou peixe, a loja é de **aquarismo** e tudo continua como na ECS Fish (espécie, tanque, quarentena,
  nome científico, dica do saquinho na entrega). Qualquer outro tipo usa **produto**, **local**, "marca ou modelo" e
  "separado (não vende)".
- As lojas criadas antes do cadastro público (ECS Fish e a demo) ficaram com o tipo "Aquarismo".
- O **robô** se apresenta conforme o tipo ("uma loja do ramo de roupas"), busca produtos pelo nome ou marca e não fala
  de peixe nem de quarentena em loja que não é de aquário. As mensagens de pedido, pagamento e entrega usam termos
  neutros ("seu pedido fica separado até..."); a dica de aclimatar o peixe só vai para loja de aquário.
- Loja que não é de aquário começa com o follow-up "ficou alguma dúvida?" (sem peixe) e com "Compra de mercadoria" no
  lugar de "Compra de peixes" nas categorias do caixa.
- Por dentro (banco e código) o produto continua se chamando espécie e o local, tanque: nada foi renomeado no banco,
  então os dados da ECS Fish não mudam.
- **Painel e vitrine** usam as palavras da loja: "Novo produto", "Estoque por local", "Buscar produto", ícones de
  caixa e prateleira em vez de peixe e água. Tamanho em cm, litros e dias de quarentena só aparecem no aquarismo;
  "mortes" vira "perdas" nas métricas e no CSV.
- **Cadastro** sugere o tipo de loja (Aquarismo, Pet shop, Roupas e acessórios, Autopeças...) e o campo passa a ser
  obrigatório.
- **Detalhes do produto (opcional):** até 8 campos livres por produto (ex.: Tamanho: M, Cor: preto, Marca: Bosch,
  Aplicação: Gol 2015). O cadastro sugere os campos do ramo da loja (roupas: tamanho, cor, tecido; autopeças: marca,
  aplicação, código; pet: marca, peso, porte...). Aparecem no catálogo e na vitrine, entram na busca da vitrine e o
  robô recebe os detalhes ao buscar o produto (e acha o produto pelo valor, ex.: "tem em preto?").


## Integrações pelo cliente (SaaS fase 2)

### Ponte por QR só para a loja original

- A conexão por QR code (ponte não oficial) **não faz parte do produto**: só a loja configurada em
  `WhatsApp__Local__LojaSlug` (a ECS Fish) vê o bloco "Conexão do WhatsApp" e usa a ponte. O dono de outra loja não
  vê o QR, não gera código e não desconecta o número da ECS Fish; para ele o WhatsApp é sempre a Meta oficial (ou o
  simulador, enquanto não conectar).
- A trava de "números permitidos" vale só para a loja da ponte.
- **Para desligar a ponte de vez** (quando a Meta oficial estiver liberada): no Render, troque `WhatsApp__Provedor`
  de `Local` para `Meta`. Nada mais muda; o simulador continua disponível.

### Limite de IA por loja

- Cada loja tem um **limite de respostas da IA por mês** (padrão `IA__LimiteRespostasMes`, 1000; 0 = sem limite).
  Conta só as respostas que saíram da IA (coluna `respostas_ia` em `uso_ia`, mês no horário de Brasília).
- O administrador muda o limite de uma loja em **Plataforma → Lojas → Editar** (vazio = padrão; 0 = sem limite; fica
  na auditoria) e vê "IA no mês" em cada loja.
- Acima do limite o robô **continua respondendo** com as respostas por regras, sem chamar o Gemini, até virar o mês.
  O dono vê o uso em **Configuração → Robô com IA**.

### Mapas com cache compartilhado

- O frete por km continua nos serviços **grátis** (BrasilAPI, OpenStreetMap e OSRM), agora como serviço da
  plataforma com **cache compartilhado entre todas as lojas**: cada CEP localizado (`local_cep`) e cada rota de carro
  calculada (`rota_cache`, coordenadas arredondadas em ~11 m) ficam guardados. Uma loja aproveita o que outra já
  calculou e só a primeira consulta sai para a internet.
- Rota guardada vale 180 dias; depois é calculada de novo. Quando o serviço de rotas está fora do ar, o frete usa a
  linha reta corrigida e essa conta não fica no cache.

### Botão "Conectar Mercado Pago"

- Em **Configuração → Cartão**, o dono clica em **Conectar Mercado Pago**, entra na conta dele no Mercado Pago e
  autoriza. O sistema troca o código pelo token da loja (OAuth da aplicação da plataforma), guarda cifrado e volta para
  Configuração com o aviso "Mercado Pago conectado". O dinheiro do cartão cai na conta da loja.
- O token vale 180 dias e **renova sozinho** (verificação a cada 6 horas; renova quando faltam menos de 30 dias). Se a
  renovação falhar (o dono revogou o acesso), o log avisa e o dono precisa conectar de novo.
- Os avisos de pagamento das lojas conectadas pelo botão chegam no mesmo webhook (`/api/v1/webhooks/mercadopago`),
  assinados com o segredo da aplicação da plataforma (`MercadoPago__OAuth__WebhookSecret`).
- Colar o Access Token à mão continua possível ("Prefere colar o Access Token à mão?"), e é o único jeito enquanto a
  aplicação da plataforma não estiver configurada.
- **Configuração (Lucas):** criar no Mercado Pago (Suas integrações) uma aplicação da plataforma do tipo Checkout Pro
  com OAuth; em "URLs de redirecionamento" pôr
  `https://lagchat.com.br/api/v1/mercadopago/oauth/retorno`; em Webhooks, a URL
  `https://lagchat.com.br/api/v1/webhooks/mercadopago` com o evento Order; no Render, as variáveis
  `MercadoPago__OAuth__ClientId`, `MercadoPago__OAuth__ClientSecret` e `MercadoPago__OAuth__WebhookSecret`.

### Botão "Conectar WhatsApp" (Embedded Signup)

- Em **Configuração → WhatsApp oficial (Meta)**, o dono clica em **Conectar WhatsApp**. Abre a janela da Meta: ele
  entra com o Facebook da empresa, cria ou escolhe a conta do WhatsApp Business e o número. No fim o sistema troca o
  código pelo token da empresa, **inscreve o app da plataforma nos webhooks** da conta (as mensagens chegam em
  `/api/v1/webhooks/whatsapp`), **registra o número** na Cloud API com um PIN de duas etapas novo (guardado cifrado) e
  liga o número na loja. Se a loja ainda não tinha número na vitrine, passa a usar o conectado.
- Um número só pode estar em uma loja. Colar o Phone Number ID e o token à mão continua possível.
- **Configuração (Lucas):** no app da plataforma na Meta for Developers, adicionar o produto WhatsApp e o Facebook
  Login for Business; criar a configuração do Embedded Signup e copiar o Configuration ID; em "Domínios permitidos"
  e "URIs de redirecionamento OAuth válidos" pôr `https://lagchat.com.br`; webhook do WhatsApp em
  `https://lagchat.com.br/api/v1/webhooks/whatsapp` (campo messages) com o `WhatsApp__VerifyToken`;
  no Render, `WhatsApp__EmbeddedSignup__AppId`, `WhatsApp__EmbeddedSignup__ConfigId`, `WhatsApp__AppSecret` e
  `WhatsApp__VerifyToken`. Para outras empresas usarem (fora das contas do Lucas), o app precisa da verificação da
  empresa e do acesso avançado (Tech Provider) na Meta.

## Planos e cobrança (SaaS fase 3)

### Planos e teste grátis

- Três planos, com preço e limites no código (`Domain/Lojas/Assinatura.cs`): Essencial R$ 297 (500 conversas, 2
  usuários, 300 produtos, 2.500 respostas com IA), Profissional R$ 497 (1.500, 5, 2.000, 7.500, cartão e entregas) e
  Completo R$ 797 (4.000, 15, sem limite de produtos, 20.000, cartão, entregas e domínio próprio).
- Tabela `assinatura` (uma por loja): plano, status (Teste, Ativa, Cancelada, Cortesia, Isenta), fim do teste, pago
  até, cortesia até e a assinatura do Mercado Pago. A situação do dia (Teste, Em dia, Carência, Bloqueada) é calculada.
- Loja nova pelo cadastro começa no **teste grátis de 7 dias** (plano Profissional, ou o que vier em `plano` no
  cadastro). Os 7 dias contam a partir da confirmação do e-mail.
- Lojas de antes da cobrança (sem linha em `assinatura`) e a **loja original (ECS Fish)** são **isentas**: sem
  mensalidade, sem bloqueio e sem limites de plano.
- Painel: menu da conta → **Assinatura** (só o dono): plano atual, situação, vencimento e os planos.

### Limites por plano

- **Conversas**: cliente diferente que escreveu no mês (horário de Brasília), sem o simulador. O robô atende os
  primeiros N clientes do mês; cliente novo além do limite vai para a equipe ("Limite de conversas do plano
  atingido") e o robô não responde. Quem já estava sendo atendido não é cortado.
- **Respostas com IA**: o limite da loja agora vem do plano (2.500, 7.500, 20.000). Um limite próprio da loja
  (Plataforma → Lojas → Editar) ainda vale por cima. Lojas isentas seguem com `IA__LimiteRespostasMes`.
- **Usuários ativos** (2, 5, 15): criar ou reativar além do limite é recusado. **Produtos** ativos (300, 2.000, sem
  limite): cadastrar além do limite é recusado.
- **Cartão e entregas** (Profissional e Completo): no Essencial a cobrança sai só com Pix, a tela de cartão avisa,
  a agenda de entregas some do menu e não dá para criar entregador. **Domínio próprio** (Completo) ainda não existe
  no sistema: fica só marcado no plano.
- Painel: Assinatura → **Uso do plano**, com barras de conversas, IA, usuários e produtos.

### Mensalidade pelo Mercado Pago da plataforma

- Assinatura recorrente na conta do **Lucas** (API de Assinaturas, `/preapproval`, sem plano associado, pagamento
  pendente): o dono clica em **Assinar** na tela Assinatura, informa o e-mail da conta do Mercado Pago que paga e vai
  para o link do Mercado Pago. No teste grátis, a primeira cobrança sai quando o teste acaba.
- Avisos: `subscription_preapproval` (assinatura mudou) e `subscription_authorized_payment` (cobrança do mês), em
  `/api/v1/webhooks/assinatura` ou na URL que a aplicação já usa (`/api/v1/webhooks/mercadopago`). O sistema relê
  tudo na API com o token da plataforma; aviso falso não muda nada.
- Cada cobrança aprovada soma um mês ao "pago até" (a partir do fim do teste ou do mês anterior). Aviso repetido não
  soma de novo (tabela `pagamento_assinatura`).
- Trocar de plano com a assinatura paga muda o valor das próximas cobranças e o plano vale na hora. Link que ficou sem
  pagar é cancelado quando o dono gera outro. **Cancelar** para a cobrança; a loja usa até o fim do que pagou.
- Botão **Conferir pagamento** (e a volta do Mercado Pago) lê a assinatura na hora, sem esperar o aviso.
- Configurar no Render: `Assinaturas__MercadoPago__AccessToken` (conta do Lucas) e, opcional,
  `Assinaturas__MercadoPago__WebhookSecret`. Sem o token, a tela diz que o pagamento ainda não está ligado.

### Carência, bloqueio e e-mails

- **Carência**: 7 dias depois do vencimento (fim do teste, do mês pago ou da cortesia) tudo funciona, com faixa
  amarela no topo do painel. `Assinaturas__DiasCarencia` muda os dias.
- **Bloqueio** depois da carência: o robô não responde e os follow-ups automáticos param (as mensagens dos clientes
  continuam chegando no painel); o painel fica **só leitura** (403 `assinatura_bloqueada` em tudo que muda dados,
  menos Assinatura, login e o painel da plataforma); faixa vermelha no topo. Pagou, volta na hora. A loja original e
  as isentas nunca bloqueiam.
- **E-mails** para os donos (de hora em hora, cada um uma vez só, tabela `aviso_assinatura`): teste acabando (2 dias
  antes), mensalidade em aberto, loja bloqueada, conversas ou IA em 80% e 100% do mês; e na hora do aviso do Mercado
  Pago: pagamento confirmado, recusado, assinatura cancelada.
- E-mail por SMTP (Gmail, já existia) ou **Resend** (`Email__Resend__ApiKey`, camada grátis de 3.000 por mês; sem
  domínio verificado o Resend só entrega no e-mail da própria conta, então serve depois do domínio).

### Super admin: assinatura das lojas

- Plataforma → Lojas mostra o plano e a situação de cada loja; o detalhe da loja tem o bloco **Assinatura** com o
  botão **Mudar**: trocar o plano (se a loja paga pelo Mercado Pago, a próxima cobrança vem com o valor novo; loja
  isenta que ganha plano começa 7 dias de teste), dar **cortesia** (até uma data ou sem fim, com motivo), dar **mais
  dias de teste**, **isentar** ou **voltar à cobrança normal**. Tudo fica na auditoria. A loja original não muda.

### O que configurar para cobrar de verdade

1. Render → `Assinaturas__MercadoPago__AccessToken` = Access Token de **produção** da conta do Mercado Pago do Lucas
   (para testar antes, o de um vendedor de teste). Opcional: `Assinaturas__MercadoPago__WebhookSecret`.
2. Mercado Pago → Suas integrações → a aplicação → **Webhooks**: URL
   `https://lagchat.com.br/api/v1/webhooks/mercadopago` (ou `/api/v1/webhooks/assinatura`) com os
   eventos de **Planos e assinaturas** marcados, além do Order que já existe.
3. E-mail: o SMTP do Gmail (`Email__Smtp__*`) já serve. Depois do domínio, dá para trocar pelo Resend
   (`Email__Resend__ApiKey` e `Email__Remetente` com o domínio verificado).
4. Opcional: `Assinaturas__DiasCarencia` (padrão 7).

## Domínio e site da marca

- **Domínio:** `lagchat.com.br`, com DNS no Cloudflare. Passo a passo em [producao/dominio.md](producao/dominio.md).
- **Página inicial** em `/`: apresenta a LAG CHAT (recursos, como funciona, planos) com botões para o cadastro e o
  login. O painel continua em `/painel` e as vitrines em `/<loja>`.
- **Política de privacidade** (`/privacidade`) e **termos de uso** (`/termos`) da plataforma, escritos para a
  verificação da empresa na Meta, o app da Meta (Embedded Signup) e o app do Mercado Pago: papéis de controladora e
  operadora na LGPD, dados recebidos da Meta e do Mercado Pago, provedores, transferência internacional, retenção,
  instruções de exclusão de dados (`/privacidade#exclusao-de-dados`), planos, cobrança e regras para os clientes das lojas.
- As três páginas são HTML estático em `frontend/site` (o build copia para a raiz da publicação) e não passam pelas
  Functions. A API só redireciona `/privacidade` e `/termos` para o site, para que endereços antigos continuem valendo.
- O endereço `inicio` passou a ser reservado (não pode ser usado como endereço de loja).

## Senha esquecida do dono (super admin)

- Em **Plataforma → Lojas → Editar**, o campo **Nova senha do dono** redefine a senha de quem é dono da loja (mesmas
  regras do cadastro: 8 caracteres, com letra e número). Vazio mantém a senha. As sessões abertas do dono caem, e a
  auditoria registra "senha do dono redefinida" (sem a senha).
- Para alguém da equipe, o próprio dono já redefine em **Usuários**.

## Assistente de configuração (SaaS fase 5)

### Checklist da loja nova (API)

A loja que nasce pelo `/cadastro` tem um checklist de 7 passos para ficar pronta para vender sem suporte:

| Passo | Fica feito quando |
|-------|-------------------|
| Dados da loja | o dono salva nome, tipo de loja e horário de atendimento (`PUT /config/loja`) |
| Produtos e estoque | existe pelo menos um produto com saldo disponível (o mesmo que aparece na vitrine) |
| WhatsApp | a loja tem a conta oficial conectada (botão da Meta ou token colado); a loja da ponte por QR conta como conectada |
| Pix e cartão | a chave Pix está pronta ou o Mercado Pago está conectado |
| Frete e entregas | o frete por km está ativo com o CEP da loja. Some da conta no plano sem entregas (Essencial) |
| Robô de atendimento | o dono confirma que revisou as mensagens do robô |
| Teste no simulador | existe pelo menos uma conversa no simulador |

Produtos, WhatsApp e pagamento são obrigatórios: sem eles a loja não aparece como "pronta para vender". Qualquer passo
pode ficar para depois (pular) e voltar a pendente. Rotas, só para o dono: `GET /config/assistente`,
`POST /config/assistente/{passo}/confirmar` (loja e robô), `POST /config/assistente/{passo}/pular`
(`{ "pular": true|false }`), `POST /config/assistente/concluir` e `/reabrir`, e `GET/PUT /config/loja`. Mudar o nome
da loja renova a sessão, então o menu já mostra o nome novo.

As lojas que já existiam antes do assistente (ECS Fish, demo e as cadastradas até aqui) ficam com o assistente
concluído pela migração e não veem o passo a passo.

### Tela "Primeiros passos" (painel)

- Loja nova: ao abrir o painel, o dono cai em **Primeiros passos** (`/primeiros-passos`) até concluir ou fechar o
  assistente. Enquanto o assistente está aberto **ou** a loja ainda não está pronta para vender (mesmo depois de
  fechar o assistente), o item "Primeiros passos" fica no menu (no celular, no menu da conta) e todas as telas mostram
  uma faixa no topo com o que falta e o botão "Continuar configuração". A faixa se atualiza a cada troca de tela.
- À esquerda, a lista dos passos com o que está pronto, o que ficou para depois e o que é necessário para vender;
  no celular a lista rola de lado. Abre no primeiro passo que falta, e "Próximo" pula os que já ficaram prontos sozinhos.
- Cada passo usa o mesmo bloco da tela de Configuração: dados da loja (nome, tipo, horário, novo), WhatsApp oficial e
  quem o robô pode atender, Pix e cartão, frete por km, robô (uso da IA e as 4 mensagens prontas) e um botão que abre o
  simulador em Conversas já aberto (`/conversas?simular=1`). Produtos leva ao Catálogo e ao Estoque.
- "Deixar para depois" pula o passo; "Conferir" relê o checklist depois de configurar. "Fechar assistente" (ou
  "Concluir" no último passo) leva para Conversas se a loja já está pronta para vender, senão para Configuração.
- Em Configuração, o bloco **Primeiros passos** mostra quantos passos faltam e reabre o assistente.
- No modo suporte do super admin o assistente não abre sozinho.

### Cadastro rápido de produtos no assistente

- No passo **Produtos e estoque**, o dono cadastra o que vende com a quantidade que tem: um por vez (nome, preço,
  quantidade) ou **colando da planilha** (até 300 linhas; colunas nome, preço e quantidade copiadas do Excel/Google
  Planilhas ou separadas por ponto e vírgula; preço como "R$ 1.234,50" ou "12.50"; a linha de títulos é ignorada).
- Rota `POST /config/assistente/produtos` (`{ itens: [...] }` ou `{ planilha: "..." }`). Se alguma linha tiver erro,
  nada é salvo e a resposta aponta a linha. Nome igual a um produto ativo (sem diferenciar maiúsculas) só soma estoque.
- O estoque entra já liberado (sem quarentena) no primeiro local de venda da loja; se não houver, cria "Estoque da
  loja" ("Tanque de venda" no aquarismo). O produto aparece na vitrine na hora. Respeita o limite de produtos do plano.

## Ajustes de layout

- Dicas e erros dos campos com mais de uma linha (texto longo ou tela de celular) não ficam mais por cima do campo de
  baixo: a mensagem ocupa espaço e empurra o resto (regra global em `styles.scss`, vale para todo o painel).
- Assinatura → Uso do plano: os quatro indicadores (conversas, respostas com IA, usuários, produtos) viraram cartões
  do mesmo tamanho, com o rótulo em cima, o número embaixo e a barra sempre no pé (4 por linha; 2 no celular).
- Configuração: o bloco "WhatsApp: quem o robô pode atender" não passa mais da borda no celular e tem o mesmo
  espaçamento dos outros blocos.
