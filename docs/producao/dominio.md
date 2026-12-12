# Domínio lagchat.com.br

Registrado no Registro.br em 12/12/2026. O DNS fica no Cloudflare (plano grátis), que já hospeda o site, o painel e
as vitrines (projeto Pages `sistema-vendas-gestao`). A API continua no Render; o Pages repassa `/api` e `/health`
para ela, então **tudo usa um endereço só**:

| Endereço | O que é |
| --- | --- |
| https://lagchat.com.br | página inicial da marca (`frontend/site/inicio.html`) |
| https://lagchat.com.br/privacidade | política de privacidade (Meta, Mercado Pago, LGPD) |
| https://lagchat.com.br/privacidade#exclusao-de-dados | instruções de exclusão de dados (pedido pela Meta) |
| https://lagchat.com.br/termos | termos de uso |
| https://lagchat.com.br/painel | painel das lojas e da plataforma |
| https://lagchat.com.br/painel/cadastro | cadastro de loja nova |
| https://lagchat.com.br/&lt;loja&gt; | vitrine de cada loja (ex.: `/ecsfish`) |
| https://lagchat.com.br/api/... | API (webhooks da Meta e do Mercado Pago, OAuth) |

O endereço `sistema-vendas-gestao.pages.dev` continua funcionando, e `www.lagchat.com.br` redireciona para o domínio
sem `www`.

## 1. Cloudflare: adicionar o domínio

1. Entrar em https://dash.cloudflare.com (a mesma conta do projeto Pages).
2. **Adicionar um domínio** (Add a domain / Onboard a domain) → digitar `lagchat.com.br` → manter "Quick scan" →
   **Continuar** → escolher o plano **Free**.
3. Ele vai mostrar a lista de registros DNS encontrados (deve vir vazia ou quase): **Continuar** sem mudar nada.
4. Ele mostra **dois servidores de nome** (nameservers), algo como `ana.ns.cloudflare.com` e `bob.ns.cloudflare.com`.
   Copie os dois exatamente como aparecem.

## 2. Registro.br: trocar os servidores DNS

1. Entrar em https://registro.br → **Painel** → clicar em `lagchat.com.br`.
2. Na parte **DNS**, clicar em **Alterar servidores DNS**.
3. Apagar os servidores atuais (se houver) e colocar os dois do Cloudflare: Servidor 1 e Servidor 2. Salvar.
4. Se o Registro.br avisar sobre **DNSSEC**, aceite desativar (o Cloudflare não usa o DNSSEC do Registro.br). Dá para
   ligar o DNSSEC do Cloudflare depois (item 6).
5. Voltar ao Cloudflare e clicar em **Verificar servidores de nome agora** (Check nameservers). A troca costuma levar
   de alguns minutos a 2 horas; quando terminar, o domínio aparece como **Ativo** e o Cloudflare manda um e-mail.

## 3. Cloudflare Pages: ligar o domínio ao site (raiz e www)

Só depois de o domínio estar **Ativo**:

1. **Workers e Pages** → projeto `sistema-vendas-gestao` → aba **Domínios personalizados** (Custom domains) →
   **Configurar um domínio personalizado** → `lagchat.com.br` → **Continuar** → **Ativar domínio**. O Cloudflare cria
   o registro DNS sozinho. O certificado HTTPS sai em alguns minutos (status "Ativo").
2. Repetir com `www.lagchat.com.br`.
3. Redirecionar o `www` para o domínio sem `www`: no domínio `lagchat.com.br` → **Regras** (Rules) → **Visão geral** →
   **Criar regra** → **Regra de redirecionamento** → escolher o modelo **Redirect from WWW to root** (redirecionar
   do www para a raiz), código 301, manter a string de consulta → **Implantar**.
4. Em **SSL/TLS** → **Certificados de borda**, ligar **Sempre usar HTTPS**.

Teste: abrir https://lagchat.com.br (página inicial), https://lagchat.com.br/painel (login),
https://lagchat.com.br/ecsfish (vitrine) e https://www.lagchat.com.br (deve cair no endereço sem www).

## 4. E-mails contato@ e privacidade@ (grátis)

As páginas de privacidade e termos usam `contato@lagchat.com.br` e `privacidade@lagchat.com.br`. Para recebê-los no
seu Gmail sem pagar nada:

1. No domínio → **E-mail** → **Roteamento de e-mail** (Email Routing) → **Começar** / **Habilitar**. Aceite os
   registros DNS (MX e TXT) que ele propõe.
2. **Endereços personalizados** → criar `contato` e `privacidade`, com destino o seu Gmail. Confirmar o e-mail de
   verificação que chega no Gmail.

Isso também ajuda na verificação da empresa na Meta: ela pode mandar o código para um e-mail `@lagchat.com.br`.

Mais tarde, para os e-mails do sistema saírem como `nao-responda@lagchat.com.br`: criar conta no Resend, adicionar
o domínio lá, copiar os registros DNS que ele mostra para o Cloudflare e definir no Render `Email__Resend__ApiKey` e
`Email__Remetente`.

## 5. Render: variáveis a trocar

No serviço `sistema-vendas-api` → **Environment**:

| Variável | Valor novo | Observação |
| --- | --- | --- |
| `Vitrine__UrlBase` | `https://lagchat.com.br` | link do catálogo que o robô manda ao cliente |
| `Plataforma__UrlPainel` | `https://lagchat.com.br/painel` | já é o padrão do código; se a variável existir com o endereço `pages.dev`, troque ou apague |
| `MercadoPago__OAuth__RedirectUri` | apagar, se existir | sem ela, o sistema usa `https://lagchat.com.br/api/v1/mercadopago/oauth/retorno` |

Não precisa mudar: `API_URL` no Cloudflare Pages (continua apontando para o Render) e as demais variáveis.

Depois de salvar, o Render reinicia a API sozinho. Os usuários precisam entrar de novo no endereço novo (o login é
por domínio).

## 6. Opcional

- **DNSSEC:** no Cloudflare → DNS → Configurações → **Habilitar DNSSEC**; ele mostra os dados do registro DS para
  colar no Registro.br (DNS → DNSSEC). Aumenta a segurança, mas não é obrigatório.

## Onde usar o domínio novo

### Meta (verificação da empresa e app)

- **Verificação da empresa** (business.facebook.com → Central de segurança → Verificação): site `https://lagchat.com.br`.
  Se pedir para verificar o domínio, escolha a opção de **registro TXT no DNS** e crie o registro no Cloudflare
  (DNS → Registros → Adicionar → TXT, nome `@`, conteúdo que a Meta mostrar).
- **App da Meta** → Configurações do app → Básico:
  - Domínios do app: `lagchat.com.br`
  - URL da Política de Privacidade: `https://lagchat.com.br/privacidade`
  - URL dos Termos de Serviço: `https://lagchat.com.br/termos`
  - URL de instruções de exclusão de dados: `https://lagchat.com.br/privacidade#exclusao-de-dados`
  - Site: `https://lagchat.com.br`
- **Facebook Login for Business** → Configurações: "Domínios permitidos para o SDK do JavaScript" e "URIs de
  redirecionamento do OAuth válidos": `https://lagchat.com.br/`
- **WhatsApp → Configuração → Webhook**: URL `https://lagchat.com.br/api/v1/webhooks/whatsapp`, campo `messages`,
  token = o mesmo de `WhatsApp__VerifyToken`.

### Mercado Pago (aplicação da plataforma, OAuth)

- URL do site: `https://lagchat.com.br`
- URL de redirecionamento: `https://lagchat.com.br/api/v1/mercadopago/oauth/retorno`
- Webhooks: `https://lagchat.com.br/api/v1/webhooks/mercadopago`, eventos **Order** e **Planos e assinaturas**.
- Política de privacidade e termos, se pedir: os mesmos endereços acima.
