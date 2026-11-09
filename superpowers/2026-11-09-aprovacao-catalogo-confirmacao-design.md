# Cadastro em análise, catálogo por link e confirmação de pedido — design (api-whatsapp-seller)

- **Data:** 2026-11-09
- **Status:** aprovado em brainstorming
- **Dono do contrato de dados/API:** IntegBlind — `IntegBlind_automatizacaoWhatsapp/docs/superpowers/specs/2026-11-09-distribuidora-aprovacao-reserva-design.md` (DDL, payloads do outbox, rotas). Esta spec só descreve o lado do bot.
- **Specs irmãs:** central (`2026-11-09-aprovacao-revendedor-distribuidoras-design.md`), catálogo (`2026-11-09-catalogo-por-distribuidora-design.md`).

## 1. Contexto

Novo entendimento do negócio: revendedor (contato no Bling) é atendido por
uma distribuidora (vendedor no Bling, com depósito próprio). O cadastro feito
pelo bot **não libera mais o menu**: precisa ser aprovado pelo financeiro na
central. Pedido passa a ser feito no **catálogo web** (link com token), e o
bot só **confirma** o carrinho. Pedido por texto livre ("2x sorvete…" +
"terminar") sai.

## 2. Pré-requisito: reconciliar branches

`origin/main` (PR #1 `catalogo-web`: `CatalogoController`, `ProdutoRepository`,
`Produto`) e `feat/central-cremollati` (canal Central, `MensagensBot`,
`CentralSecret`, reset, foto) divergiram desde `c58fd22`; `origin/main`
**apaga** os arquivos do canal Central.

1. Base do trabalho = `feat/central-cremollati`.
2. **Não** trazer `CatalogoController`/`ICatalogoService`/`CatalogoService`/
   `IProdutoRepository`/`ProdutoRepository`/`Models/Produto.cs`: o catálogo
   passa a falar com o IntegBlind (decisão do brainstorming).
3. Remover `obj/` versionado e `_pasta_duplicada_backup/` se ainda existirem.
4. Merge em `main` ao final, com `feat/central-cremollati` prevalecendo.

## 3. Etapas da conversa

`EtapaConversa` ganha:

| Valor | Etapa |
|---|---|
| 9 | `AguardandoCep` |
| 10 | `AguardandoNumero` |
| 11 | `AguardandoAprovacao` |
| 12 | `AguardandoConfirmacaoPedido` |

(`AguardandoTelefone = 4` e `NovoPedido = 6` deixam de ser usadas; ficam no
enum para conversas antigas — `NovoPedido` cai no menu na próxima mensagem.)

### 3.1 Cadastro

```
AguardandoCpf → AguardandoNome → AguardandoEmail
  → AguardandoCep → AguardandoNumero → AguardandoFotoFachada
  → (grava cliente 'pendente') → AguardandoAprovacao
```

- **CEP:** aceita com/sem traço; 8 dígitos. Consulta ViaCEP
  (`https://viacep.com.br/ws/{cep}/json/`, timeout 5 s, `HttpClient` tipado).
  Achou: "📍 *Rua X, Bairro Y — Cidade/UF*. Agora envie o *número* e, se
  tiver, o complemento (ex.: _123, sala 2_)." Guarda em colunas temporárias
  da conversa (ver §6). `erro: true`: "CEP não encontrado, confira". Falha de
  rede: aceita o CEP mesmo assim, guarda só o CEP e pede número + "nome da
  rua" no mesmo texto (financeiro confere).
- **Número:** texto 1–120 chars; separa número (até a primeira vírgula) e
  complemento (resto).
- Passos passam a ser "1 de 5" … "5 de 5" (nome, e-mail, CEP, número, foto).
- **Foto (final):** `CreateClienteComFotoAsync` grava também o endereço e
  `CLI_STATUS_APROVACAO='pendente'`. Mensagem nova `CadastroEmAnalise`:
  "✅ Recebemos seu cadastro! Ele está *em análise pela nossa equipe
  financeira*. Assim que for aprovado, avisaremos você por aqui. 🙂"
- **Cliente já existente encontrado pelo CPF/telefone (`ProcessarCpf`):**
  - `aprovado` → menu (como hoje).
  - `pendente` → `AguardandoAprovacao` + `CadastroEmAnalise` (variante "seu cadastro ainda está em análise").
  - `recusado` → `CadastroRecusadoRefazer` com o motivo e opções *1 - Refazer cadastro* / *2 - Falar com atendente*.

### 3.2 AguardandoAprovacao

Qualquer mensagem → "Seu cadastro ainda está em análise. Assim que for
aprovado, avisaremos aqui." No máximo 1 resposta a cada 30 min por conversa
(evita bot respondendo cada mensagem; usar `IMemoryCache`). Depois dessa
resposta, o atendimento humano via central continua possível.

### 3.3 Recusado

Evento `cadastro_recusado` (§4) → mensagem com motivo + *1 - Refazer cadastro*
/ *2 - Falar com atendente*; etapa fica `AguardandoAprovacao` com marca de
recusa (`CON_ULTIMA_MENSAGEM = 'recusado'`):

- `1` → `AguardandoCep` (reaproveita nome/e-mail/CPF; refaz endereço e foto).
  Ao final, `UPDATE tb_cliente` (endereço, nova foto em `tb_cliente_foto`,
  `CLI_STATUS_APROVACAO='pendente'`, `CLI_MOTIVO_RECUSA=NULL`,
  `CLI_STATUS_SINCRONIZACAO='pendente'` para o IntegBlind atualizar o contato
  no Bling) em vez de criar outro cliente.
- `2` → mensagem "Um atendente vai falar com você" (a central já mostra o
  ticket; nenhum estado novo).

### 3.4 Menu (cliente aprovado)

```
*1* - Fazer um novo pedido
*2* - Acompanhar meus pedidos
```

- `1`: `POST {INTEGBLIND_URL}/integracao/admin/catalogo/tokens`
  (`X-Integ-Secret`) com `{ cliente }` → envia
  "🛒 Monte seu pedido no nosso catálogo: {url}\n\nO link vale por 24 horas.
  Quando terminar, toque em *Finalizar pedido* e volte aqui para confirmar."
  Etapa continua `MenuCliente`. 409 (cliente não aprovado / distribuidora
  inativa) → mensagem de indisponível + log. Falha de rede → "tente de novo em
  instantes".
- `2`: lista os 5 últimos pedidos do cliente (`tb_pedido` por `PED_CLICODIGO`,
  exceto `Cancelado`/`Expirado`), uma linha cada: `#<PED_CODIGO> • <data> •
  <PED_BLING_SITUACAO ?? PED_STATUS>` + `(reserva)` quando `PED_TIPO='reserva'`.
  Volta ao menu. (Substitui "digite o número do pedido".)

### 3.5 AguardandoConfirmacaoPedido

Entrada via evento `pedido_aguardando_confirmacao` (§4). Mensagem:

```
🧾 *Confira seu pedido nº 42*

• 10x Sorvete de Chocolate 2L — R$ 359,40
   ↳ 6 disponíveis agora, 4 ficarão *sob reserva*
• 2x Picolé de Coco — R$ 12,00

*Total: R$ 371,40*

Itens sob reserva viram um pedido separado e são entregues quando o estoque
da sua distribuidora chegar.

*1* - Confirmar
*2* - Alterar
*3* - Cancelar
```

- Nome e quantidade **exatamente** do payload (que vem de `tb_pedido_item`).
- Linha de reserva só quando `reserva > 0`; parágrafo de reserva só se algum item tiver reserva.
- `1` → `UPDATE tb_pedido SET PED_STATUS='Recebido' WHERE PED_CODIGO=@p AND PED_STATUS='AguardandoConfirmacao'`;
  0 linhas afetadas = expirou/cancelado → "Esse pedido não está mais
  disponível, faça um novo pelo menu". Sucesso → "✅ Pedido confirmado! Já
  estamos enviando para a sua distribuidora. Você receberá o número em
  instantes." → `MenuCliente`, `CON_PEDCODIGO=NULL`.
- `2` → token com `pedidoAlterar` → envia link "Ajuste seu pedido aqui: {url}"
  (o carrinho vem preenchido; ao reenviar, o IntegBlind cancela o 42 e gera
  novo evento). Etapa fica.
- `3` → `PED_STATUS='Cancelado'` (mesma guarda de status) → "Pedido cancelado" + menu.
- Outro texto → repete as opções.
- Novo `pedido_aguardando_confirmacao` chegando com outro pedido pendente:
  o anterior é marcado `Cancelado` (se ainda `AguardandoConfirmacao`) e o
  novo passa a valer.

## 4. Worker do outbox

`EventoBotWorker : BackgroundService` (registrado em `Program.cs`).

- A cada 5 s: `SELECT ... FROM tb_Integ_Bling_Evento_Bot WHERE IBEB_Status='pendente' ORDER BY IBEB_Codigo LIMIT 50`.
- Por evento: em transação, `SELECT ... FOR UPDATE SKIP LOCKED` na linha (evita duas réplicas processarem igual).
- Resolve telefone: `tb_conversa` por `CON_CLICODIGO` (mais recente); fallback `tb_cliente.CLI_TELEFONE` (cria conversa se não houver).
- Aplica a transição + envia mensagem via `IEnvioMensagemService` (canal Central/Twilio, igual ao bot).
- Sucesso → `processado`, `IBEB_Processado_Em`. Erro → `IBEB_Tentativas+1`, `IBEB_Ultimo_Erro`; com 5 tentativas → `falha` (log de erro).
- **Ordem:** muda a etapa e grava **antes** de enviar; se o envio falhar, o evento volta para retry e o reenvio é idempotente (mesmo texto, etapa já certa).

| Tipo | Transição | Mensagem |
|---|---|---|
| `cadastro_aprovado` | → `MenuCliente` (se estava em `AguardandoAprovacao`) | "🎉 Seu cadastro foi *aprovado*! Você será atendido pela *{distribuidora}*." + Menu |
| `cadastro_recusado` | fica `AguardandoAprovacao` + marca recusa | §3.3 |
| `pedido_aguardando_confirmacao` | → `AguardandoConfirmacaoPedido`, `CON_PEDCODIGO` | §3.5 |
| `pedido_status` | nenhuma | "📦 Pedido *nº {numeroBling}*: {situacao}" (+ "Reserva *nº {numeroBlingReserva}* aguardando estoque" na primeira vez) |
| `reserva_disponivel` | nenhuma | "🎉 Chegou estoque! Sua reserva *nº {numeroBling}* já pode ser entregue: {itens}. A distribuidora vai entrar em contato." |
| `pedido_expirado` | → `MenuCliente` se `CON_PEDCODIGO` = pedido | "Seu pedido nº {pedido} expirou sem confirmação. Para pedir de novo, escolha *1* no menu." |

Mensagem enviada com a conversa `Finalizada` (ticket fechado): envia mesmo
assim e **não** reabre; a próxima mensagem do cliente reabre como hoje.
`ReabrirConversa` passa a respeitar `AguardandoAprovacao` e
`AguardandoConfirmacaoPedido` (não joga para o menu).

## 5. Config nova (`appsettings` / env)

| Chave | Uso |
|---|---|
| `IntegBlind:Url` | base do IntegBlind |
| `IntegBlind:Secret` | header `X-Integ-Secret` |
| `EventoBot:IntervaloSegundos` | default 5 |

## 6. Banco (lado do seller)

DDL é aplicado pelo IntegBlind (ver spec dele). O seller passa a ler/gravar:

- `tb_cliente`: colunas de endereço e `CLI_STATUS_APROVACAO` (insert/update no cadastro).
- `tb_conversa.CON_PEDCODIGO`.
- `tb_pedido` (`PED_STATUS` nas transições de confirmação), `tb_pedido_item` (leitura para "Acompanhar").
- `tb_Integ_Bling_Evento_Bot` (consumo).
- Endereço parcial durante o cadastro: guardado em `CON_ULTIMA_MENSAGEM` como
  JSON (`{"cep":..,"logradouro":..,"bairro":..,"cidade":..,"uf":..}`) — evita
  colunas novas em `tb_conversa` para dado transitório.

## 7. Testes

- `BotServiceTests`: cadastro completo com CEP (ViaCEP fake: ok, erro, timeout), cliente existente por status (aprovado/pendente/recusado), refazer cadastro após recusa (update, não insert), menu 1 (token ok/409/falha), menu 2 lista, confirmação 1/2/3 incl. pedido já expirado, `ReabrirConversa` nas etapas novas.
- `EventoBotWorkerTests`: cada tipo; retry e `falha` após 5; envio falho não perde a transição; telefone por fallback.
- `MensagensBot`: snapshot do resumo com e sem reserva, valores em pt-BR (`R$ 1.234,50`).

## 8. Fora de escopo

- Botões interativos do WhatsApp (templates Twilio): segue numérico.
- Aviso à distribuidora (fase 2).
- Pedido por texto livre (removido).
