# Cadastro em análise, catálogo por link e confirmação de pedido — Implementation Plan (api-whatsapp-seller)

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** O bot coleta CEP/número no cadastro, deixa o revendedor "em análise" até a aprovação da central, envia o link do catálogo (token gerado pelo IntegBlind), confirma o carrinho pelo WhatsApp e consome o outbox `tb_Integ_Bling_Evento_Bot` (aprovação, recusa, confirmação, status, reserva, expiração).

**Architecture:** `BotService` continua sendo a máquina de estados por `EtapaConversa`, com dependências novas pequenas e testáveis: `ICepService` (ViaCEP), `IIntegBlindClient` (gera link), `IPedidoCatalogoRepository` (confirmar/cancelar/listar), `IEventoBotRepository` + `EventoBotProcessor` (um evento por vez) + `EventoBotWorker` (BackgroundService). DDL é aplicado pelo IntegBlind.

**Tech Stack:** .NET 8, ASP.NET Core, Dapper + MySqlConnector, xUnit + Moq + FluentAssertions.

**Spec:** `superpowers/2026-11-09-aprovacao-catalogo-confirmacao-design.md`. Contrato de dados/rotas: spec do IntegBlind (§3, §6.2). **Pré-requisito:** DDL do IntegBlind aplicado (Task 1 do plano dele) e rota `POST /integracao/admin/catalogo/tokens` no ar (Task 19 dele) para o teste manual.

**Diferença em relação à spec (decidida no plano do IntegBlind):** o evento `pedido_status` vem **um por pedido** — `{"pedido":42,"tipo":"normal"|"reserva","numeroBling":"1234","situacao":"Em aberto"}` — em vez de A e B no mesmo payload.

Comandos (rodar na raiz `C:\api-whatsapp-seller`):
- Testes: `dotnet test API_WHATSAPP_SELLER.Tests/API_WHATSAPP_SELLER.Tests.csproj`
- Build: `dotnet build API_WHATSAPP_SELLER/API_WHATSAPP_SELLER.csproj`

---

## Mapa de arquivos

| Arquivo | Responsabilidade |
|---|---|
| `Models/Enum/EtapaConversa.cs` | etapas 9–12 |
| `Models/Conversa.cs`, `Models/ClienteModel.cs` | `CON_PEDCODIGO`; endereço e status de aprovação |
| `Models/EnderecoParcial.cs` (novo) | endereço em construção guardado em `CON_ULTIMA_MENSAGEM` (JSON) |
| `Models/IntegBlindSettings.cs` (novo) | `IntegBlind:Url`, `IntegBlind:Secret`, `EventoBot:IntervaloSegundos` |
| `Models/EventoBot.cs` (novo) | linha do outbox + payloads |
| `Models/PedidoResumo.cs` (novo) | linha de "Acompanhar meus pedidos" |
| `Services/ViaCepService.cs` + `Interfaces/ICepService.cs` | consulta CEP |
| `Services/IntegBlindClient.cs` + `Interfaces/IIntegBlindClient.cs` | `POST /integracao/admin/catalogo/tokens` |
| `Repository/PedidoCatalogoRepository.cs` + `Interfaces/IPedidoCatalogoRepository.cs` | confirmar/cancelar/listar |
| `Repository/EventoBotRepository.cs` + `Interfaces/IEventoBotRepository.cs` | outbox |
| `Services/EventoBotProcessor.cs` | aplica 1 evento (transição + mensagem) |
| `Services/EventoBotWorker.cs` | laço do BackgroundService |
| `Services/MensagensBot.cs` | textos novos |
| `Services/BotService.cs` | etapas novas; remove pedido por texto |
| `Repository/ClienteRepository.cs`, `Repository/ConversaRepository.cs` | colunas novas |
| `Program.cs`, `appsettings.json` | DI e config |

---

### Task 0: Reconciliar branches e limpar o repositório

**Files:** git apenas.

- [ ] **Step 1: Atualizar e partir de `feat/central-cremollati`**

```bash
git fetch origin
git switch feat/central-cremollati
git switch -c feat/aprovacao-catalogo
```

- [ ] **Step 2: Trazer o histórico de `origin/main` sem trazer o catálogo .NET**

```bash
git merge --no-commit --no-ff origin/main
# conflitos/arquivos vindos de main: manter SEMPRE a versão deste branch
git checkout --ours -- API_WHATSAPP_SELLER/Controllers/WhatsappController.cs API_WHATSAPP_SELLER/Program.cs \
  API_WHATSAPP_SELLER/Services/BotService.cs API_WHATSAPP_SELLER/Services/TwilioService.cs \
  API_WHATSAPP_SELLER/Repository/ClienteRepository.cs API_WHATSAPP_SELLER/appsettings.json 2>/dev/null || true
# arquivos que main apagou e este branch usa: restaurar
git checkout HEAD -- API_WHATSAPP_SELLER/Filters/CentralSecretAttribute.cs API_WHATSAPP_SELLER/Models/CentralSettings.cs \
  API_WHATSAPP_SELLER/Models/Enum/CanalEnvio.cs API_WHATSAPP_SELLER/Services/CentralMensagemService.cs \
  API_WHATSAPP_SELLER/Services/MensagensBot.cs API_WHATSAPP_SELLER/Interfaces/IEnvioMensagemService.cs \
  API_WHATSAPP_SELLER/Interfaces/IMidiaService.cs API_WHATSAPP_SELLER/Services/MidiaService.cs
# o catálogo agora é servido pelo IntegBlind: não trazer
git rm -q --cached -f API_WHATSAPP_SELLER/Controllers/CatalogoController.cs API_WHATSAPP_SELLER/Interfaces/ICatalogoService.cs \
  API_WHATSAPP_SELLER/Services/CatalogoService.cs API_WHATSAPP_SELLER/Interfaces/IProdutoRepository.cs \
  API_WHATSAPP_SELLER/Repository/ProdutoRepository.cs API_WHATSAPP_SELLER/Models/Produto.cs \
  API_WHATSAPP_SELLER/Interfaces/ITwilioMidiaService.cs API_WHATSAPP_SELLER/Interfaces/ITwilioService.cs \
  API_WHATSAPP_SELLER/Services/TwilioMidiaService.cs 2>/dev/null || true
rm -f API_WHATSAPP_SELLER/Controllers/CatalogoController.cs API_WHATSAPP_SELLER/Interfaces/ICatalogoService.cs \
  API_WHATSAPP_SELLER/Services/CatalogoService.cs API_WHATSAPP_SELLER/Interfaces/IProdutoRepository.cs \
  API_WHATSAPP_SELLER/Repository/ProdutoRepository.cs API_WHATSAPP_SELLER/Models/Produto.cs \
  API_WHATSAPP_SELLER/Interfaces/ITwilioMidiaService.cs API_WHATSAPP_SELLER/Interfaces/ITwilioService.cs \
  API_WHATSAPP_SELLER/Services/TwilioMidiaService.cs
# obj/ versionado em main: remover do índice
git rm -r -q --cached API_WHATSAPP_SELLER/obj API_WHATSAPP_SELLER.Tests/obj 2>/dev/null || true
```

- [ ] **Step 3: `.gitignore`** — garantir as linhas `bin/`, `obj/`, `_pasta_duplicada_backup/`.

- [ ] **Step 4: Verificar que o estado equivale a `feat/central-cremollati`**

```bash
git diff --stat HEAD -- API_WHATSAPP_SELLER API_WHATSAPP_SELLER.Tests   # esperado: vazio (exceto .gitignore)
dotnet build API_WHATSAPP_SELLER/API_WHATSAPP_SELLER.csproj               # Build succeeded
dotnet test API_WHATSAPP_SELLER.Tests/API_WHATSAPP_SELLER.Tests.csproj    # todos passam
```

Se `git diff --stat HEAD` listar arquivos de código, rodar `git checkout HEAD -- <arquivo>` para cada um até ficar vazio.

- [ ] **Step 5: Commit do merge**

```bash
git add .gitignore
git commit -m "chore: merge origin/main mantendo canal Central e sem catálogo .NET (servido pelo IntegBlind)"
```

---

### Task 1: Modelos, enum e configuração

**Files:**
- Modify: `API_WHATSAPP_SELLER/Models/Enum/EtapaConversa.cs`, `Models/Conversa.cs`, `Models/ClienteModel.cs`
- Create: `Models/EnderecoParcial.cs`, `Models/IntegBlindSettings.cs`, `Models/EventoBot.cs`, `Models/PedidoResumo.cs`
- Test: `API_WHATSAPP_SELLER.Tests/Models/EnderecoParcialTests.cs`

- [ ] **Step 1: Teste que falha** — `EnderecoParcialTests.cs`

```csharp
using API_WHATSAPP_SELLER.Models;
using FluentAssertions;
using Xunit;

namespace API_WHATSAPP_SELLER.Tests.Models
{
    public class EnderecoParcialTests
    {
        [Fact]
        public void SerializaEDesserializa()
        {
            var e = new EnderecoParcial { Cep = "98801000", Logradouro = "Rua A", Bairro = "Centro", Cidade = "Santo Ângelo", Uf = "RS" };
            EnderecoParcial.De(e.ParaJson()).Should().BeEquivalentTo(e);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("2x sorvete")]
        [InlineData("recusado")]
        public void TextoQueNaoEJsonViraVazio(string? texto)
        {
            EnderecoParcial.De(texto).Cep.Should().BeEmpty();
        }

        [Theory]
        [InlineData("123", "123", "")]
        [InlineData("123, sala 2", "123", "sala 2")]
        [InlineData("  S/N ,  fundos ", "S/N", "fundos")]
        public void SepararNumeroEComplemento(string texto, string numero, string complemento)
        {
            var (n, c) = EnderecoParcial.SepararNumero(texto);
            n.Should().Be(numero);
            c.Should().Be(complemento);
        }
    }
}
```

- [ ] **Step 2:** `dotnet test ... --filter EnderecoParcialTests` → FAIL (tipo inexistente).

- [ ] **Step 3: `EtapaConversa.cs`** — acrescentar após `AguardandoFotoFachada = 8`:

```csharp
        AguardandoCep = 9,
        AguardandoNumero = 10,
        AguardandoAprovacao = 11,
        AguardandoConfirmacaoPedido = 12
```

(e trocar o comentário da coluna se houver; `AguardandoTelefone`, `NovoPedido` e `AcompanhandoPedido` ficam para conversas antigas.)

- [ ] **Step 4: `Conversa.cs`** — acrescentar `public int? CON_PEDCODIGO { get; set; }`.

- [ ] **Step 5: `ClienteModel.cs`** — acrescentar:

```csharp
        public string? CLI_CEP { get; set; }
        public string? CLI_LOGRADOURO { get; set; }
        public string? CLI_NUMERO { get; set; }
        public string? CLI_COMPLEMENTO { get; set; }
        public string? CLI_BAIRRO { get; set; }
        public string? CLI_CIDADE { get; set; }
        public string? CLI_UF { get; set; }
        public string CLI_STATUS_APROVACAO { get; set; } = StatusAprovacao.Pendente;
        public string? CLI_MOTIVO_RECUSA { get; set; }
```

e, no mesmo arquivo:

```csharp
    public static class StatusAprovacao
    {
        public const string Pendente = "pendente";
        public const string Aprovado = "aprovado";
        public const string Recusado = "recusado";
    }
```

- [ ] **Step 6: `EnderecoParcial.cs`**

```csharp
using System.Text.Json;

namespace API_WHATSAPP_SELLER.Models
{
    // Endereço em construção durante o cadastro, guardado como JSON em
    // CON_ULTIMA_MENSAGEM (dado transitório; evita colunas novas em tb_conversa).
    public class EnderecoParcial
    {
        public string Cep { get; set; } = string.Empty;
        public string Logradouro { get; set; } = string.Empty;
        public string Bairro { get; set; } = string.Empty;
        public string Cidade { get; set; } = string.Empty;
        public string Uf { get; set; } = string.Empty;

        public string ParaJson() => JsonSerializer.Serialize(this);

        public static EnderecoParcial De(string? texto)
        {
            if (string.IsNullOrWhiteSpace(texto) || !texto.TrimStart().StartsWith('{'))
                return new EnderecoParcial();
            try
            {
                return JsonSerializer.Deserialize<EnderecoParcial>(texto) ?? new EnderecoParcial();
            }
            catch (JsonException)
            {
                return new EnderecoParcial();
            }
        }

        public static (string Numero, string Complemento) SepararNumero(string texto)
        {
            var partes = texto.Split(',', 2);
            return (partes[0].Trim(), partes.Length > 1 ? partes[1].Trim() : string.Empty);
        }
    }
}
```

- [ ] **Step 7: `IntegBlindSettings.cs`**

```csharp
namespace API_WHATSAPP_SELLER.Models
{
    public class IntegBlindSettings
    {
        public string Url { get; set; } = string.Empty;
        public string Secret { get; set; } = string.Empty;

        public bool EhValido() =>
            Uri.TryCreate(Url, UriKind.Absolute, out _) && !string.IsNullOrWhiteSpace(Secret);
    }

    public class EventoBotSettings
    {
        public int IntervaloSegundos { get; set; } = 5;
    }
}
```

- [ ] **Step 8: `EventoBot.cs`**

```csharp
using System.Text.Json;
using System.Text.Json.Serialization;

namespace API_WHATSAPP_SELLER.Models
{
    // Linha de tb_Integ_Bling_Evento_Bot (gravada pelo IntegBlind).
    public class EventoBot
    {
        public long IBEB_Codigo { get; set; }
        public string IBEB_Tipo { get; set; } = string.Empty;
        public int IBEB_Cli_Codigo { get; set; }
        public string IBEB_Payload { get; set; } = "{}";
        public int IBEB_Tentativas { get; set; }

        private static readonly JsonSerializerOptions Opcoes = new() { PropertyNameCaseInsensitive = true };

        public T Payload<T>() => JsonSerializer.Deserialize<T>(IBEB_Payload, Opcoes)
            ?? throw new InvalidOperationException($"payload vazio no evento {IBEB_Codigo}");
    }

    public static class TipoEventoBot
    {
        public const string CadastroAprovado = "cadastro_aprovado";
        public const string CadastroRecusado = "cadastro_recusado";
        public const string PedidoAguardandoConfirmacao = "pedido_aguardando_confirmacao";
        public const string PedidoStatus = "pedido_status";
        public const string ReservaDisponivel = "reserva_disponivel";
        public const string PedidoExpirado = "pedido_expirado";
    }

    public record PayloadAprovado(string Distribuidora);
    public record PayloadRecusado(string Motivo);
    public record ItemConfirmacao(string Nome, decimal Quantidade, decimal Preco, decimal Disponivel, decimal Reserva);
    public record PayloadConfirmacao(int Pedido, decimal Total, List<ItemConfirmacao> Itens);
    public record PayloadStatus(int Pedido, string Tipo, string NumeroBling, string Situacao);
    public record ItemReserva(string Nome, decimal Quantidade);
    public record PayloadReserva(int Pedido, string NumeroBling, List<ItemReserva> Itens);
    public record PayloadExpirado(int Pedido);
}
```

- [ ] **Step 9: `PedidoResumo.cs`**

```csharp
namespace API_WHATSAPP_SELLER.Models
{
    public class PedidoResumo
    {
        public int PED_CODIGO { get; set; }
        public DateTime PED_DATA_PEDIDO { get; set; }
        public string? PED_STATUS { get; set; }
        public string? PED_BLING_SITUACAO { get; set; }
        public string PED_TIPO { get; set; } = "normal";
    }
}
```

- [ ] **Step 10:** `dotnet test ... --filter EnderecoParcialTests` → PASS. **Commit** `git add -A API_WHATSAPP_SELLER API_WHATSAPP_SELLER.Tests && git commit -m "feat: modelos de endereço, aprovação, outbox e etapas novas da conversa"`

---

### Task 2: Repositórios de conversa e cliente (colunas novas)

**Files:**
- Modify: `Repository/ConversaRepository.cs`, `Interfaces/IConversaRepository.cs`
- Modify: `Repository/ClienteRepository.cs`, `Interfaces/IClienteRepository.cs`, `Services/ClienteService.cs`, `Interfaces/IClienteService.cs`

Dapper sobre MySQL real; sem teste unitário (o projeto não tem banco de teste). Validação no teste manual (Task 11).

- [ ] **Step 1: `ConversaRepository`** — em `BuscaPorTelefone`, acrescentar `CON_PEDCODIGO` ao `SELECT`; em `Atualizar`, acrescentar `CON_PEDCODIGO = @CON_PEDCODIGO,` antes de `CON_ULTIMA_INTERACAO`. Novo método (e na interface):

```csharp
        // Conversa mais recente do cliente (o worker do outbox não conhece o telefone).
        public async Task<Conversa?> BuscaPorCliente(int clienteId)
        {
            const string sql = @"
                SELECT CON_CODIGO, CON_TELEFONE, CON_STATUS, CON_ETAPA, CON_CPF, CON_CLICODIGO,
                       CON_NOME, CON_EMAIL, CON_ULTIMA_INTERACAO, CON_ULTIMA_MENSAGEM, CON_PEDCODIGO
                FROM tb_conversa
                WHERE CON_CLICODIGO = @clienteId
                ORDER BY CON_ULTIMA_INTERACAO DESC
                LIMIT 1";
            using var conn = Connection();
            return await conn.QueryFirstOrDefaultAsync<Conversa>(sql, new { clienteId });
        }
```

`IConversaRepository`: `Task<Conversa?> BuscaPorCliente(int clienteId);`

- [ ] **Step 2: `ClienteRepository`** — `InsertClienteSql` passa a gravar endereço e status:

```csharp
        private const string InsertClienteSql = @"
                INSERT INTO tb_cliente
                (CLI_NOME, CLI_EMAIL, CLI_TELEFONE, CLI_CPFCNPJ, CLI_CREATED_AT, CLI_LAST_UPDATED_AT,
                 CLI_CEP, CLI_LOGRADOURO, CLI_NUMERO, CLI_COMPLEMENTO, CLI_BAIRRO, CLI_CIDADE, CLI_UF,
                 CLI_STATUS_APROVACAO)
                VALUES
                (@CLI_NOME, @CLI_EMAIL, @CLI_TELEFONE, @CLI_CPFCNPJ, @CLI_CREATED_AT, @CLI_LAST_UPDATED_AT,
                 @CLI_CEP, @CLI_LOGRADOURO, @CLI_NUMERO, @CLI_COMPLEMENTO, @CLI_BAIRRO, @CLI_CIDADE, @CLI_UF,
                 'pendente');
                SELECT LAST_INSERT_ID();";
```

Nos 4 `SELECT` (`GetClientesAsync`, `GetByTelefoneAsync`, `GetByCodigoAsync`, `BuscarPorCpf`), acrescentar `CLI_STATUS_APROVACAO, CLI_MOTIVO_RECUSA` à lista de colunas.

Novo método (refazer cadastro após recusa — mesma transação para cliente + foto):

```csharp
        private const string RefazerClienteSql = @"
                UPDATE tb_cliente SET
                    CLI_CEP = @CLI_CEP, CLI_LOGRADOURO = @CLI_LOGRADOURO, CLI_NUMERO = @CLI_NUMERO,
                    CLI_COMPLEMENTO = @CLI_COMPLEMENTO, CLI_BAIRRO = @CLI_BAIRRO, CLI_CIDADE = @CLI_CIDADE, CLI_UF = @CLI_UF,
                    CLI_STATUS_APROVACAO = 'pendente', CLI_MOTIVO_RECUSA = NULL,
                    CLI_STATUS_SINCRONIZACAO = 'pendente', CLI_LAST_UPDATED_AT = NOW()
                WHERE CLI_CODIGO = @CLI_CODIGO AND CLI_STATUS_APROVACAO = 'recusado'";

        // Volta o cliente recusado para análise com endereço e foto novos. O
        // IntegBlind vê CLI_STATUS_SINCRONIZACAO='pendente' e atualiza o contato no Bling.
        public async Task<bool> RefazerCadastroAsync(Cliente cliente, FotoCliente foto)
        {
            await using var conn = new MySqlConnection(_configuration.GetConnectionString("WppSellerDB"));
            await conn.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var linhas = await conn.ExecuteAsync(RefazerClienteSql, cliente, tx);
            if (linhas == 0)
                return false;
            foto.FOT_CLICODIGO = cliente.CLI_CODIGO;
            await conn.ExecuteAsync(InsertFotoSql, foto, tx);
            await tx.CommitAsync();
            return true;
        }
```

`IClienteRepository`: `Task<bool> RefazerCadastroAsync(Cliente cliente, FotoCliente foto);`
`IClienteService` / `ClienteService`: repassar `RefazerCadastroAsync` (o `BotService` usa o service para cliente, como já faz em `CreateClienteComFotoAsync`):

```csharp
        public Task<bool> RefazerCadastroAsync(Cliente cliente, FotoCliente foto) =>
            _clienteRepository.RefazerCadastroAsync(cliente, foto);
```

(usar o nome real do campo do repositório em `ClienteService`.)

- [ ] **Step 2b:** Se algum mock de teste implementar `IClienteRepository`/`IClienteService` manualmente, acrescentar o método; com Moq nada muda.

- [ ] **Step 3:** `dotnet build` e `dotnet test` → verdes. **Commit** `git commit -am "feat: conversa guarda pedido pendente e cliente grava endereço e status de aprovação"`

---

### Task 3: Consulta de CEP (ViaCEP)

**Files:**
- Create: `Interfaces/ICepService.cs`, `Services/ViaCepService.cs`
- Test: `API_WHATSAPP_SELLER.Tests/Services/ViaCepServiceTests.cs`

- [ ] **Step 1: Teste que falha**

```csharp
using System.Net;
using System.Text;
using API_WHATSAPP_SELLER.Services;
using FluentAssertions;
using Xunit;

namespace API_WHATSAPP_SELLER.Tests.Services
{
    public class ViaCepServiceTests
    {
        private static ViaCepService Sut(FakeHandler h) => new(new HttpClient(h) { BaseAddress = new Uri("https://viacep.com.br/") });

        private static HttpResponseMessage Json(string corpo) =>
            new(HttpStatusCode.OK) { Content = new StringContent(corpo, Encoding.UTF8, "application/json") };

        [Fact]
        public async Task CepEncontrado()
        {
            var h = new FakeHandler(_ => Json("{\"cep\":\"98801-000\",\"logradouro\":\"Rua A\",\"bairro\":\"Centro\",\"localidade\":\"Santo Ângelo\",\"uf\":\"RS\"}"));
            var r = await Sut(h).ConsultarAsync("98801000");
            r.Situacao.Should().Be(SituacaoCep.Encontrado);
            r.Endereco!.Cidade.Should().Be("Santo Ângelo");
            h.Requisicoes.Single().RequestUri!.ToString().Should().Be("https://viacep.com.br/ws/98801000/json/");
        }

        [Fact]
        public async Task CepInexistente()
        {
            var r = await Sut(new FakeHandler(_ => Json("{\"erro\":true}"))).ConsultarAsync("00000000");
            r.Situacao.Should().Be(SituacaoCep.NaoEncontrado);
        }

        [Fact]
        public async Task FalhaDeRedeViraIndisponivel()
        {
            var r = await Sut(new FakeHandler(_ => throw new HttpRequestException("off"))).ConsultarAsync("98801000");
            r.Situacao.Should().Be(SituacaoCep.Indisponivel);
        }

        [Theory]
        [InlineData("98801-000", "98801000")]
        [InlineData(" 98.801-000 ", "98801000")]
        [InlineData("9880100", null)]
        [InlineData("abc", null)]
        public void Normalizar(string entrada, string? esperado)
        {
            ViaCepService.Normalizar(entrada).Should().Be(esperado);
        }
    }
}
```

`FakeHandler` já existe nos testes (usado por `CentralMensagemServiceTests`); confirmar que ele aceita `Func<HttpRequestMessage, HttpResponseMessage>` que pode lançar exceção. Se não aceitar exceção, o teste de rede lança direto do delegate — o `HttpClient` propaga como `HttpRequestException`, que o serviço trata.

- [ ] **Step 2:** `dotnet test --filter ViaCepServiceTests` → FAIL.

- [ ] **Step 3: `ICepService.cs`**

```csharp
using API_WHATSAPP_SELLER.Models;

namespace API_WHATSAPP_SELLER.Interfaces
{
    public enum SituacaoCep { Encontrado, NaoEncontrado, Indisponivel }

    public record ResultadoCep(SituacaoCep Situacao, EnderecoParcial? Endereco);

    public interface ICepService
    {
        Task<ResultadoCep> ConsultarAsync(string cep);
    }
}
```

(`SituacaoCep`/`ResultadoCep` ficam no namespace `Interfaces`; no teste, acrescentar `using API_WHATSAPP_SELLER.Interfaces;`.)

- [ ] **Step 4: `ViaCepService.cs`**

```csharp
using System.Net.Http.Json;
using System.Text.Json.Serialization;
using API_WHATSAPP_SELLER.Interfaces;
using API_WHATSAPP_SELLER.Models;

namespace API_WHATSAPP_SELLER.Services
{
    public class ViaCepService : ICepService
    {
        private readonly HttpClient _http;

        public ViaCepService(HttpClient http) => _http = http;

        public static string? Normalizar(string entrada)
        {
            var digitos = new string(entrada.Where(char.IsDigit).ToArray());
            return digitos.Length == 8 ? digitos : null;
        }

        public async Task<ResultadoCep> ConsultarAsync(string cep)
        {
            try
            {
                var r = await _http.GetFromJsonAsync<RespostaViaCep>($"ws/{cep}/json/");
                if (r == null || r.Erro)
                    return new ResultadoCep(SituacaoCep.NaoEncontrado, null);
                return new ResultadoCep(SituacaoCep.Encontrado, new EnderecoParcial
                {
                    Cep = cep, Logradouro = r.Logradouro ?? "", Bairro = r.Bairro ?? "",
                    Cidade = r.Localidade ?? "", Uf = r.Uf ?? ""
                });
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
            {
                return new ResultadoCep(SituacaoCep.Indisponivel, null);
            }
        }

        private sealed class RespostaViaCep
        {
            [JsonPropertyName("erro")] public bool Erro { get; set; }
            [JsonPropertyName("logradouro")] public string? Logradouro { get; set; }
            [JsonPropertyName("bairro")] public string? Bairro { get; set; }
            [JsonPropertyName("localidade")] public string? Localidade { get; set; }
            [JsonPropertyName("uf")] public string? Uf { get; set; }
        }
    }
}
```

Atenção: a ViaCEP às vezes devolve `"erro": "true"` (string). Se o teste real (Task 11) mostrar isso, trocar `bool Erro` por `JsonElement? Erro` e considerar erro quando `Erro is not null`.

- [ ] **Step 5:** `dotnet test --filter ViaCepServiceTests` → PASS. **Commit** `git commit -am "feat: consulta de CEP na ViaCEP"` (incluir arquivos novos com `git add`).

---

### Task 4: Cliente do IntegBlind (link do catálogo)

**Files:**
- Create: `Interfaces/IIntegBlindClient.cs`, `Services/IntegBlindClient.cs`
- Test: `API_WHATSAPP_SELLER.Tests/Services/IntegBlindClientTests.cs`

- [ ] **Step 1: Teste que falha**

```csharp
using System.Net;
using System.Text;
using API_WHATSAPP_SELLER.Interfaces;
using API_WHATSAPP_SELLER.Models;
using API_WHATSAPP_SELLER.Services;
using FluentAssertions;
using Microsoft.Extensions.Options;
using Xunit;

namespace API_WHATSAPP_SELLER.Tests.Services
{
    public class IntegBlindClientTests
    {
        private static IntegBlindClient Sut(FakeHandler h) => new(new HttpClient(h),
            Options.Create(new IntegBlindSettings { Url = "https://integ.example", Secret = "s3" }));

        [Fact]
        public async Task GerarLink_EnviaSegredoEClienteEDevolveUrl()
        {
            var h = new FakeHandler(_ => new HttpResponseMessage(HttpStatusCode.Created)
            {
                Content = new StringContent("{\"url\":\"https://cat/c/abc\",\"expiraEm\":\"2026-11-10T12:00:00Z\"}", Encoding.UTF8, "application/json")
            });

            var r = await Sut(h).GerarLinkCatalogoAsync(7, pedidoAlterar: 42);

            r.Situacao.Should().Be(SituacaoLink.Ok);
            r.Url.Should().Be("https://cat/c/abc");
            var req = h.Requisicoes.Single();
            req.RequestUri!.ToString().Should().Be("https://integ.example/integracao/admin/catalogo/tokens");
            req.Headers.GetValues("X-Integ-Secret").Single().Should().Be("s3");
            (await req.Content!.ReadAsStringAsync()).Should().Be("{\"cliente\":7,\"pedidoAlterar\":42}");
        }

        [Fact]
        public async Task GerarLink_409ViraIndisponivel()
        {
            var h = new FakeHandler(_ => new HttpResponseMessage(HttpStatusCode.Conflict)
            {
                Content = new StringContent("{\"erro\":\"cliente não aprovado\"}")
            });
            (await Sut(h).GerarLinkCatalogoAsync(7, null)).Situacao.Should().Be(SituacaoLink.ClienteSemAcesso);
        }

        [Fact]
        public async Task GerarLink_FalhaDeRede()
        {
            var h = new FakeHandler(_ => throw new HttpRequestException("off"));
            (await Sut(h).GerarLinkCatalogoAsync(7, null)).Situacao.Should().Be(SituacaoLink.Falha);
        }
    }
}
```

Se o `FakeHandler` guardar a requisição sem o corpo (o conteúdo é descartado após o envio), ajustar o `FakeHandler` para ler o corpo em `SendAsync` e guardá-lo (`CorposRecebidos`), e asserir nele.

- [ ] **Step 2:** `dotnet test --filter IntegBlindClientTests` → FAIL.

- [ ] **Step 3: `IIntegBlindClient.cs`**

```csharp
namespace API_WHATSAPP_SELLER.Interfaces
{
    public enum SituacaoLink { Ok, ClienteSemAcesso, Falha }

    public record LinkCatalogo(SituacaoLink Situacao, string? Url);

    public interface IIntegBlindClient
    {
        Task<LinkCatalogo> GerarLinkCatalogoAsync(int clienteId, int? pedidoAlterar);
    }
}
```

- [ ] **Step 4: `IntegBlindClient.cs`**

```csharp
using System.Net;
using System.Net.Http.Json;
using API_WHATSAPP_SELLER.Interfaces;
using API_WHATSAPP_SELLER.Models;
using Microsoft.Extensions.Options;

namespace API_WHATSAPP_SELLER.Services
{
    public class IntegBlindClient : IIntegBlindClient
    {
        private readonly HttpClient _http;
        private readonly IntegBlindSettings _settings;

        public IntegBlindClient(HttpClient http, IOptions<IntegBlindSettings> options)
        {
            _http = http;
            _settings = options.Value;
        }

        public async Task<LinkCatalogo> GerarLinkCatalogoAsync(int clienteId, int? pedidoAlterar)
        {
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Post,
                    _settings.Url.TrimEnd('/') + "/integracao/admin/catalogo/tokens")
                {
                    Content = JsonContent.Create(new { cliente = clienteId, pedidoAlterar })
                };
                req.Headers.Add("X-Integ-Secret", _settings.Secret);

                using var resp = await _http.SendAsync(req);
                if (resp.StatusCode == HttpStatusCode.Conflict || resp.StatusCode == HttpStatusCode.NotFound)
                    return new LinkCatalogo(SituacaoLink.ClienteSemAcesso, null);
                if (!resp.IsSuccessStatusCode)
                    return new LinkCatalogo(SituacaoLink.Falha, null);

                var corpo = await resp.Content.ReadFromJsonAsync<RespostaLink>();
                return string.IsNullOrEmpty(corpo?.Url)
                    ? new LinkCatalogo(SituacaoLink.Falha, null)
                    : new LinkCatalogo(SituacaoLink.Ok, corpo.Url);
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
            {
                return new LinkCatalogo(SituacaoLink.Falha, null);
            }
        }

        private sealed record RespostaLink(string Url);
    }
}
```

`JsonContent.Create` usa camelCase por padrão (`cliente`, `pedidoAlterar`), batendo com o teste. `ReadFromJsonAsync` usa `JsonSerializerDefaults.Web` (case-insensitive), então `url` → `Url`.

- [ ] **Step 5:** `dotnet test --filter IntegBlindClientTests` → PASS. **Commit** `git commit -m "feat: cliente HTTP do IntegBlind para gerar link do catálogo"`

---

### Task 5: Repositório de pedidos do catálogo

**Files:**
- Create: `Interfaces/IPedidoCatalogoRepository.cs`, `Repository/PedidoCatalogoRepository.cs`

- [ ] **Step 1: Interface**

```csharp
using API_WHATSAPP_SELLER.Models;

namespace API_WHATSAPP_SELLER.Interfaces
{
    public interface IPedidoCatalogoRepository
    {
        // true = estava AguardandoConfirmacao e mudou; false = expirou/cancelado/já confirmado.
        Task<bool> ConfirmarAsync(int pedidoId, int clienteId);
        Task<bool> CancelarAsync(int pedidoId, int clienteId);
        Task<List<PedidoResumo>> UltimosAsync(int clienteId, int quantidade);
    }
}
```

- [ ] **Step 2: Implementação**

```csharp
using API_WHATSAPP_SELLER.Interfaces;
using API_WHATSAPP_SELLER.Models;
using Dapper;
using MySqlConnector;

namespace API_WHATSAPP_SELLER.Repository
{
    public class PedidoCatalogoRepository : IPedidoCatalogoRepository
    {
        private readonly IConfiguration _configuration;

        public PedidoCatalogoRepository(IConfiguration configuration) => _configuration = configuration;

        private MySqlConnection Connection() => new(_configuration.GetConnectionString("WppSellerDB"));

        // 'Recebido' é o gatilho do ciclo de pedido do IntegBlind.
        public async Task<bool> ConfirmarAsync(int pedidoId, int clienteId) =>
            await MudarStatus(pedidoId, clienteId, "Recebido");

        public async Task<bool> CancelarAsync(int pedidoId, int clienteId) =>
            await MudarStatus(pedidoId, clienteId, "Cancelado");

        private async Task<bool> MudarStatus(int pedidoId, int clienteId, string status)
        {
            const string sql = @"
                UPDATE tb_pedido SET PED_STATUS = @status, PED_ATUALIZADO_EM = NOW()
                WHERE PED_CODIGO = @pedidoId AND PED_CLICODIGO = @clienteId AND PED_STATUS = 'AguardandoConfirmacao'";
            await using var conn = Connection();
            return await conn.ExecuteAsync(sql, new { status, pedidoId, clienteId }) == 1;
        }

        public async Task<List<PedidoResumo>> UltimosAsync(int clienteId, int quantidade)
        {
            const string sql = @"
                SELECT PED_CODIGO, PED_DATA_PEDIDO, PED_STATUS, PED_BLING_SITUACAO, PED_TIPO
                FROM tb_pedido
                WHERE PED_CLICODIGO = @clienteId AND PED_STATUS NOT IN ('Cancelado', 'Expirado', 'AguardandoConfirmacao')
                ORDER BY PED_CODIGO DESC
                LIMIT @quantidade";
            await using var conn = Connection();
            return (await conn.QueryAsync<PedidoResumo>(sql, new { clienteId, quantidade })).ToList();
        }
    }
}
```

- [ ] **Step 3:** `dotnet build` → OK. **Commit** `git add -A API_WHATSAPP_SELLER && git commit -m "feat: repositório de confirmação e listagem de pedidos do catálogo"`

---

### Task 6: Textos do bot

**Files:**
- Modify: `Services/MensagensBot.cs`
- Test: `API_WHATSAPP_SELLER.Tests/Services/MensagensBotTests.cs` (criar)

- [ ] **Step 1: Testes que falham**

```csharp
using API_WHATSAPP_SELLER.Models;
using API_WHATSAPP_SELLER.Services;
using FluentAssertions;
using Xunit;

namespace API_WHATSAPP_SELLER.Tests.Services
{
    public class MensagensBotTests
    {
        [Fact]
        public void ResumoComReserva()
        {
            var texto = MensagensBot.ResumoPedido(new PayloadConfirmacao(42, 371.40m, new()
            {
                new ItemConfirmacao("Sorvete de Chocolate 2L", 10, 35.94m, 6, 4),
                new ItemConfirmacao("Picolé de Coco", 2, 6m, 2, 0)
            }));
            texto.Should().Contain("*Confira seu pedido nº 42*");
            texto.Should().Contain("• 10x Sorvete de Chocolate 2L — R$ 359,40");
            texto.Should().Contain("↳ 6 disponíveis agora, 4 ficarão *sob reserva*");
            texto.Should().Contain("• 2x Picolé de Coco — R$ 12,00");
            texto.Should().Contain("*Total: R$ 371,40*");
            texto.Should().Contain("pedido separado");
            texto.Should().EndWith("*1* - Confirmar\n*2* - Alterar\n*3* - Cancelar");
        }

        [Fact]
        public void ResumoSemReservaNaoFalaDeReserva()
        {
            var texto = MensagensBot.ResumoPedido(new PayloadConfirmacao(1, 12m, new() { new ItemConfirmacao("Picolé", 2, 6m, 2, 0) }));
            texto.Should().NotContain("reserva");
        }

        [Fact]
        public void ValoresEmPtBr()
        {
            MensagensBot.Reais(1234.5m).Should().Be("R$ 1.234,50");
            MensagensBot.Quantidade(2.5m).Should().Be("2,5");
            MensagensBot.Quantidade(10m).Should().Be("10");
        }

        [Fact]
        public void StatusPorTipo()
        {
            MensagensBot.StatusPedidoBling(new PayloadStatus(42, "normal", "1234", "Em aberto"))
                .Should().Be("📦 Pedido *nº 1234*: Em aberto");
            MensagensBot.StatusPedidoBling(new PayloadStatus(43, "reserva", "1235", "Aguardando estoque"))
                .Should().Be("📦 Reserva *nº 1235*: Aguardando estoque");
        }
    }
}
```

- [ ] **Step 2:** `dotnet test --filter MensagensBotTests` → FAIL.

- [ ] **Step 3: Textos** — em `MensagensBot.cs`:

Trocar `Menu` por:

```csharp
        public const string Menu =
            "*Como podemos te ajudar?* Responda com o número da opção desejada:\n\n" +
            "*1* - Fazer um novo pedido\n" +
            "*2* - Acompanhar meus pedidos";
```

Trocar `CadastroNaoEncontrado` ("São só 3 passos") e as mensagens de passo para 5 passos:

```csharp
        public const string CadastroNaoEncontrado =
            "Não encontramos nenhum cadastro com esse documento, mas não se preocupe: " +
            "vamos fazer o seu agora mesmo! São 5 passos: nome, e-mail, CEP, número e uma foto da fachada.\n\n" +
            "*Passo 1 de 5:* qual é o seu nome ou o nome da sua empresa?";

        public const string NomeInvalido =
            "Não recebi o nome. 🙂\n\n" +
            "*Passo 1 de 5:* por favor, digite o seu nome ou o nome da sua empresa.";

        public static string PedirEmail(string? nome) =>
            $"Obrigado{(string.IsNullOrWhiteSpace(nome) ? "" : $", *{nome.Trim()}*")}! 😊\n\n" +
            "*Passo 2 de 5:* qual é o seu e-mail?\n" +
            "Exemplo: _nome@email.com_";

        public const string PedirCep =
            "*Passo 3 de 5:* qual é o *CEP* do seu estabelecimento? (só os números)\n" +
            "Exemplo: _98801000_";

        public const string CepInvalido =
            "O CEP tem *8 números*. Confira e envie novamente, por favor.\nExemplo: _98801000_";

        public const string CepNaoEncontrado =
            "Não encontramos esse CEP. 🤔 Confira e envie novamente, por favor.";

        public static string PedirNumero(EnderecoParcial e) =>
            $"📍 *{e.Logradouro}, {e.Bairro} — {e.Cidade}/{e.Uf}*\n\n" +
            "*Passo 4 de 5:* envie o *número* e, se tiver, o complemento.\nExemplo: _123, sala 2_";

        public const string PedirNumeroERua =
            "*Passo 4 de 5:* não conseguimos consultar o CEP agora. Envie o *nome da rua, o número* " +
            "e, se tiver, o complemento.\nExemplo: _Rua das Flores 123, sala 2_";

        public const string NumeroInvalido =
            "Não entendi o número. 🙂 Envie o número e, se tiver, o complemento.\nExemplo: _123, sala 2_";

        public const string PedirFotoFachada =
            "Perfeito! *Passo 5 de 5:* envie uma *foto da fachada* do seu estabelecimento. 📸\n\n" +
            "Ela ajuda nossa equipe a identificar o seu estabelecimento. " +
            "Você pode tirar a foto agora mesmo pela câmera do WhatsApp.";
```

Remover `CadastroConcluido` e acrescentar:

```csharp
        public const string CadastroEmAnalise =
            "✅ Recebemos seu cadastro! Ele está *em análise pela nossa equipe financeira*. " +
            "Assim que for aprovado, avisaremos você por aqui. 🙂";

        public const string AindaEmAnalise =
            "Seu cadastro ainda está *em análise* pela nossa equipe financeira. " +
            "Assim que for aprovado, avisaremos você por aqui. 🙂";

        public static string CadastroAprovado(string distribuidora) =>
            $"🎉 Seu cadastro foi *aprovado*! Você será atendido pela *{distribuidora}*.\n\n" + Menu;

        public static string CadastroRecusado(string motivo) =>
            "😕 Seu cadastro *não foi aprovado*.\n\n" +
            $"*Motivo:* {motivo}\n\n" +
            "*1* - Refazer cadastro\n*2* - Falar com atendente";

        public const string OpcaoRecusaInvalida =
            "Responda *1* para refazer o cadastro ou *2* para falar com um atendente.";

        public const string AtendenteVaiFalar =
            "Certo! Um atendente vai falar com você por aqui em breve. 🙂";
```

Pedido (remover `NovoPedidoIniciado`, `ItemAdicionado`, `ItemFormatoInvalido`, `ItemQuantidade*`, `PedidoSemItens`, `PedidoFinalizado`, `ErroAoRegistrarPedido`, `PedirNumeroPedido`, `NumeroPedidoInvalido`, `PedidoNaoEncontrado`, `StatusPedido`, `ExemploItem`, `ComoConcluirOuCancelar`, `VoltarAoMenu` **depois** de remover os usos na Task 7/8) e acrescentar:

```csharp
        private static readonly System.Globalization.CultureInfo PtBr = new("pt-BR");

        public static string Reais(decimal valor) => "R$ " + valor.ToString("N2", PtBr);

        public static string Quantidade(decimal q) => q.ToString("0.###", PtBr);

        public static string LinkCatalogo(string url) =>
            "🛒 Monte seu pedido no nosso catálogo:\n" + url + "\n\n" +
            "O link vale por 24 horas. Quando terminar, toque em *Enviar para confirmação* e volte aqui para confirmar.";

        public static string LinkAlterar(string url) =>
            "✏️ Ajuste seu pedido aqui (os itens já estão no carrinho):\n" + url;

        public const string CatalogoIndisponivel =
            "No momento não conseguimos abrir o catálogo para o seu cadastro. Um atendente vai te ajudar por aqui. 🙏";

        public const string CatalogoFalha =
            "Tivemos um problema para gerar o link do catálogo. 😕 Tente de novo em instantes escolhendo *1*.";

        public static string ResumoPedido(PayloadConfirmacao p)
        {
            var sb = new System.Text.StringBuilder();
            sb.Append($"🧾 *Confira seu pedido nº {p.Pedido}*\n\n");
            foreach (var it in p.Itens)
            {
                sb.Append($"• {Quantidade(it.Quantidade)}x {it.Nome} — {Reais(it.Quantidade * it.Preco)}\n");
                if (it.Reserva > 0)
                    sb.Append($"   ↳ {Quantidade(it.Disponivel)} disponíveis agora, {Quantidade(it.Reserva)} ficarão *sob reserva*\n");
            }
            sb.Append($"\n*Total: {Reais(p.Total)}*\n\n");
            if (p.Itens.Any(i => i.Reserva > 0))
                sb.Append("Itens sob reserva viram um pedido separado e são entregues quando o estoque da sua distribuidora chegar.\n\n");
            sb.Append("*1* - Confirmar\n*2* - Alterar\n*3* - Cancelar");
            return sb.ToString();
        }

        public const string OpcaoConfirmacaoInvalida = "Responda *1* para confirmar, *2* para alterar ou *3* para cancelar.";

        public const string PedidoConfirmado =
            "✅ Pedido confirmado! Já estamos enviando para a sua distribuidora. Você receberá o número em instantes.";

        public const string PedidoIndisponivel =
            "Esse pedido não está mais disponível. Para pedir de novo, escolha *1* no menu.\n\n" + Menu;

        public const string PedidoCancelado =
            "Tudo bem, o pedido foi cancelado e nada foi enviado. 👍\n\n" + Menu;

        public static string StatusPedidoBling(PayloadStatus s) =>
            $"📦 {(s.Tipo == "reserva" ? "Reserva" : "Pedido")} *nº {s.NumeroBling}*: {s.Situacao}";

        public static string ReservaDisponivel(PayloadReserva r) =>
            $"🎉 Chegou estoque! Sua reserva *nº {r.NumeroBling}* já pode ser entregue:\n" +
            string.Join("\n", r.Itens.Select(i => $"• {Quantidade(i.Quantidade)}x {i.Nome}")) +
            "\n\nA distribuidora vai entrar em contato.";

        public static string PedidoExpirado(int pedido) =>
            $"Seu pedido nº {pedido} expirou sem confirmação. Para pedir de novo, escolha *1* no menu.";

        public static string MeusPedidos(IReadOnlyList<PedidoResumo> pedidos)
        {
            if (pedidos.Count == 0)
                return "Você ainda não tem pedidos. Para fazer um, escolha *1*.\n\n" + Menu;
            var linhas = pedidos.Select(p =>
                $"• #{p.PED_CODIGO} • {p.PED_DATA_PEDIDO:dd/MM} • {p.PED_BLING_SITUACAO ?? p.PED_STATUS ?? "Recebido"}" +
                (p.PED_TIPO == "reserva" ? " (reserva)" : ""));
            return "📦 *Seus últimos pedidos:*\n" + string.Join("\n", linhas) + "\n\n" + Menu;
        }
```

- [ ] **Step 4:** `dotnet test --filter MensagensBotTests` → PASS (build pode quebrar por textos removidos ainda usados — **não** remover os textos antigos neste passo; removê-los ao fim da Task 8). **Commit** `git commit -am "feat: textos de análise, recusa, catálogo, confirmação e status"`

---

### Task 7: BotService — cadastro com CEP/número, análise e recusa

**Files:**
- Modify: `Services/BotService.cs`
- Test: `API_WHATSAPP_SELLER.Tests/Services/BotServiceTests.cs`

- [ ] **Step 1: Construtor** — `BotService` recebe também `ICepService cepService, IIntegBlindClient integBlind, IPedidoCatalogoRepository pedidosCatalogo, IMemoryCache cache` (campos `_cep`, `_integBlind`, `_pedidosCatalogo`, `_cache`). Em `BotServiceTests`, criar os mocks e passar no construtor:

```csharp
        private readonly Mock<ICepService> _cepMock = new();
        private readonly Mock<IIntegBlindClient> _integBlindMock = new();
        private readonly Mock<IPedidoCatalogoRepository> _pedidosCatalogoMock = new();
        private readonly IMemoryCache _cache = new MemoryCache(new MemoryCacheOptions());
```

(`using Microsoft.Extensions.Caching.Memory;`). O `IPedidoService` deixa de ser usado pelo bot: remover do construtor e dos testes.

- [ ] **Step 2: Testes que falham** (acrescentar a `BotServiceTests`; apagar os testes de `NovoPedido`/`AcompanhandoPedido` por texto livre)

```csharp
        [Fact]
        public async Task Email_Valido_PedeCep()
        {
            var conversa = NovaConversa(EtapaConversa.AguardandoEmail);
            _conversaRepositoryMock.Setup(r => r.BuscaPorTelefone(conversa.CON_TELEFONE)).ReturnsAsync(conversa);

            await Enviar(conversa.CON_TELEFONE, "a@b.com");

            conversa.CON_ETAPA.Should().Be(EtapaConversa.AguardandoCep);
            _envioServiceMock.Verify(e => e.EnviarMensagem(conversa.CON_TELEFONE, MensagensBot.PedirCep), Times.Once);
        }

        [Fact]
        public async Task Cep_Encontrado_GuardaEnderecoEPedeNumero()
        {
            var conversa = NovaConversa(EtapaConversa.AguardandoCep);
            _conversaRepositoryMock.Setup(r => r.BuscaPorTelefone(conversa.CON_TELEFONE)).ReturnsAsync(conversa);
            var end = new EnderecoParcial { Cep = "98801000", Logradouro = "Rua A", Bairro = "Centro", Cidade = "Santo Ângelo", Uf = "RS" };
            _cepMock.Setup(c => c.ConsultarAsync("98801000")).ReturnsAsync(new ResultadoCep(SituacaoCep.Encontrado, end));

            await Enviar(conversa.CON_TELEFONE, "98801-000");

            conversa.CON_ETAPA.Should().Be(EtapaConversa.AguardandoNumero);
            EnderecoParcial.De(conversa.CON_ULTIMA_MENSAGEM).Cidade.Should().Be("Santo Ângelo");
        }

        [Fact]
        public async Task Cep_Invalido_E_NaoEncontrado_PermanecemNaEtapa()
        {
            var conversa = NovaConversa(EtapaConversa.AguardandoCep);
            _conversaRepositoryMock.Setup(r => r.BuscaPorTelefone(conversa.CON_TELEFONE)).ReturnsAsync(conversa);
            _cepMock.Setup(c => c.ConsultarAsync("00000000")).ReturnsAsync(new ResultadoCep(SituacaoCep.NaoEncontrado, null));

            await Enviar(conversa.CON_TELEFONE, "123");
            await Enviar(conversa.CON_TELEFONE, "00000000");

            conversa.CON_ETAPA.Should().Be(EtapaConversa.AguardandoCep);
            _envioServiceMock.Verify(e => e.EnviarMensagem(conversa.CON_TELEFONE, MensagensBot.CepInvalido), Times.Once);
            _envioServiceMock.Verify(e => e.EnviarMensagem(conversa.CON_TELEFONE, MensagensBot.CepNaoEncontrado), Times.Once);
        }

        [Fact]
        public async Task Cep_ViaCepFora_AceitaCepEPedeRuaENumero()
        {
            var conversa = NovaConversa(EtapaConversa.AguardandoCep);
            _conversaRepositoryMock.Setup(r => r.BuscaPorTelefone(conversa.CON_TELEFONE)).ReturnsAsync(conversa);
            _cepMock.Setup(c => c.ConsultarAsync("98801000")).ReturnsAsync(new ResultadoCep(SituacaoCep.Indisponivel, null));

            await Enviar(conversa.CON_TELEFONE, "98801000");

            conversa.CON_ETAPA.Should().Be(EtapaConversa.AguardandoNumero);
            EnderecoParcial.De(conversa.CON_ULTIMA_MENSAGEM).Cep.Should().Be("98801000");
            _envioServiceMock.Verify(e => e.EnviarMensagem(conversa.CON_TELEFONE, MensagensBot.PedirNumeroERua), Times.Once);
        }

        [Fact]
        public async Task Numero_GuardaEPedeFoto()
        {
            var conversa = NovaConversa(EtapaConversa.AguardandoNumero);
            conversa.CON_ULTIMA_MENSAGEM = new EnderecoParcial { Cep = "98801000", Logradouro = "Rua A" }.ParaJson();
            _conversaRepositoryMock.Setup(r => r.BuscaPorTelefone(conversa.CON_TELEFONE)).ReturnsAsync(conversa);

            await Enviar(conversa.CON_TELEFONE, "123, sala 2");

            conversa.CON_ETAPA.Should().Be(EtapaConversa.AguardandoFotoFachada);
            conversa.CON_ULTIMA_MENSAGEM.Should().Contain("\"Numero\":\"123\"").And.Contain("sala 2");
        }

        [Fact]
        public async Task Foto_CriaClientePendenteComEnderecoEAvisaAnalise()
        {
            var conversa = ConversaAguardandoFoto();
            conversa.CON_ULTIMA_MENSAGEM = new EnderecoParcial { Cep = "98801000", Logradouro = "Rua A", Numero = "123",
                Complemento = "sala 2", Bairro = "Centro", Cidade = "Santo Ângelo", Uf = "RS" }.ParaJson();
            _midiaServiceMock.Setup(m => m.BaixarAsync(UrlFoto)).ReturnsAsync(new MidiaBaixada { Conteudo = new byte[] { 1 } });
            _clienteServiceMock.Setup(s => s.CreateClienteComFotoAsync(It.IsAny<Cliente>(), It.IsAny<FotoCliente>())).ReturnsAsync(9);

            await Enviar(conversa.CON_TELEFONE, "", Foto());

            _clienteServiceMock.Verify(s => s.CreateClienteComFotoAsync(
                It.Is<Cliente>(c => c.CLI_CEP == "98801000" && c.CLI_NUMERO == "123" && c.CLI_CIDADE == "Santo Ângelo"),
                It.IsAny<FotoCliente>()), Times.Once);
            conversa.CON_ETAPA.Should().Be(EtapaConversa.AguardandoAprovacao);
            conversa.CON_CLICODIGO.Should().Be(9);
            _envioServiceMock.Verify(e => e.EnviarMensagem(conversa.CON_TELEFONE, MensagensBot.CadastroEmAnalise), Times.Once);
        }

        [Theory]
        [InlineData(StatusAprovacao.Aprovado, EtapaConversa.MenuCliente)]
        [InlineData(StatusAprovacao.Pendente, EtapaConversa.AguardandoAprovacao)]
        [InlineData(StatusAprovacao.Recusado, EtapaConversa.AguardandoAprovacao)]
        public async Task Cpf_ClienteExistente_VaiParaEtapaDoStatus(string status, EtapaConversa esperada)
        {
            var conversa = NovaConversa(EtapaConversa.AguardandoCpf);
            _conversaRepositoryMock.Setup(r => r.BuscaPorTelefone(conversa.CON_TELEFONE)).ReturnsAsync(conversa);
            _clienteServiceMock.Setup(s => s.BuscaPorCpf("12345678900")).ReturnsAsync(new Cliente
            { CLI_CODIGO = 1, CLI_NOME = "F", CLI_CPFCNPJ = "12345678900", CLI_STATUS_APROVACAO = status, CLI_MOTIVO_RECUSA = "CNPJ baixado" });

            await Enviar(conversa.CON_TELEFONE, "12345678900");

            conversa.CON_ETAPA.Should().Be(esperada);
            if (status == StatusAprovacao.Recusado)
            {
                conversa.CON_ULTIMA_MENSAGEM.Should().Be(BotService.MarcaRecusado);
                _envioServiceMock.Verify(e => e.EnviarMensagem(conversa.CON_TELEFONE, MensagensBot.CadastroRecusado("CNPJ baixado")), Times.Once);
            }
        }

        [Fact]
        public async Task EmAnalise_RespondeNoMaximoUmaVezACada30Min()
        {
            var conversa = NovaConversa(EtapaConversa.AguardandoAprovacao);
            conversa.CON_CODIGO = 77;
            _conversaRepositoryMock.Setup(r => r.BuscaPorTelefone(conversa.CON_TELEFONE)).ReturnsAsync(conversa);

            await Enviar(conversa.CON_TELEFONE, "oi");
            await Enviar(conversa.CON_TELEFONE, "alô?");

            _envioServiceMock.Verify(e => e.EnviarMensagem(conversa.CON_TELEFONE, MensagensBot.AindaEmAnalise), Times.Once);
        }

        [Fact]
        public async Task Recusado_Opcao1_VoltaParaCep_Opcao2_Atendente()
        {
            var conversa = NovaConversa(EtapaConversa.AguardandoAprovacao);
            conversa.CON_ULTIMA_MENSAGEM = BotService.MarcaRecusado;
            _conversaRepositoryMock.Setup(r => r.BuscaPorTelefone(conversa.CON_TELEFONE)).ReturnsAsync(conversa);

            await Enviar(conversa.CON_TELEFONE, "2");
            _envioServiceMock.Verify(e => e.EnviarMensagem(conversa.CON_TELEFONE, MensagensBot.AtendenteVaiFalar), Times.Once);
            conversa.CON_ETAPA.Should().Be(EtapaConversa.AguardandoAprovacao);

            await Enviar(conversa.CON_TELEFONE, "1");
            conversa.CON_ETAPA.Should().Be(EtapaConversa.AguardandoCep);
            conversa.CON_ULTIMA_MENSAGEM.Should().Be(BotService.MarcaRefazendo);
        }

        [Fact]
        public async Task Refazendo_FotoAtualizaClienteRecusado()
        {
            var conversa = ConversaAguardandoFoto();
            conversa.CON_CLICODIGO = 9;
            conversa.CON_ULTIMA_MENSAGEM = new EnderecoParcial { Cep = "98801000", Numero = "5", Refazendo = true }.ParaJson();
            _midiaServiceMock.Setup(m => m.BaixarAsync(UrlFoto)).ReturnsAsync(new MidiaBaixada { Conteudo = new byte[] { 1 } });
            _clienteServiceMock.Setup(s => s.RefazerCadastroAsync(It.IsAny<Cliente>(), It.IsAny<FotoCliente>())).ReturnsAsync(true);

            await Enviar(conversa.CON_TELEFONE, "", Foto());

            _clienteServiceMock.Verify(s => s.RefazerCadastroAsync(It.Is<Cliente>(c => c.CLI_CODIGO == 9 && c.CLI_NUMERO == "5"), It.IsAny<FotoCliente>()), Times.Once);
            _clienteServiceMock.Verify(s => s.CreateClienteComFotoAsync(It.IsAny<Cliente>(), It.IsAny<FotoCliente>()), Times.Never);
            conversa.CON_ETAPA.Should().Be(EtapaConversa.AguardandoAprovacao);
        }
```

Estes testes usam `Numero`, `Complemento` e `Refazendo` em `EnderecoParcial`: acrescentar ao modelo (Task 1) as propriedades

```csharp
        public string Numero { get; set; } = string.Empty;
        public string Complemento { get; set; } = string.Empty;
        // true quando o cliente recusado está refazendo o cadastro (atualiza em vez de criar).
        public bool Refazendo { get; set; }
```

e rodar de novo `EnderecoParcialTests` (o `BeEquivalentTo` continua passando).

- [ ] **Step 3:** `dotnet test --filter BotServiceTests` → FAIL.

- [ ] **Step 4: Implementar no `BotService`**

Constantes públicas:

```csharp
        public const string MarcaRecusado = "recusado";
        public const string MarcaRefazendo = "{\"Refazendo\":true}";
        private static readonly TimeSpan JanelaAvisoAnalise = TimeSpan.FromMinutes(30);
```

`ProcessarMensagem` — `switch` passa a ser:

```csharp
                case EtapaConversa.AguardandoCpf: await ProcessarCpf(conversa, texto); break;
                case EtapaConversa.AguardandoNome: await ProcessarNome(conversa, texto); break;
                case EtapaConversa.AguardandoEmail: await ProcessarEmail(conversa, texto); break;
                case EtapaConversa.AguardandoCep: await ProcessarCep(conversa, texto); break;
                case EtapaConversa.AguardandoNumero: await ProcessarNumero(conversa, texto); break;
                case EtapaConversa.AguardandoFotoFachada: await ProcessarFotoFachada(conversa, mensagem.Midia); break;
                case EtapaConversa.AguardandoAprovacao: await ProcessarEmAnalise(conversa, texto); break;
                case EtapaConversa.AguardandoConfirmacaoPedido: await ProcessarConfirmacao(conversa, texto); break;
                default: await ProcessarMenu(conversa, texto); break; // MenuCliente e etapas antigas (NovoPedido, AcompanhandoPedido)
```

`ProcessarCpf` — no ramo `cliente != null`, trocar o bloco por:

```csharp
            if (cliente != null)
            {
                conversa.CON_CPF = cliente.CLI_CPFCNPJ;
                conversa.CON_CLICODIGO = cliente.CLI_CODIGO;
                await IrParaEtapaDoStatus(conversa, cliente);
                return;
            }
```

com:

```csharp
        private async Task IrParaEtapaDoStatus(Conversa conversa, Cliente cliente)
        {
            switch (cliente.CLI_STATUS_APROVACAO)
            {
                case StatusAprovacao.Aprovado:
                    conversa.CON_ETAPA = EtapaConversa.MenuCliente;
                    await _conversaRepository.Atualizar(conversa);
                    await Responder(conversa.CON_TELEFONE, MensagensBot.ClienteEncontrado(cliente.CLI_NOME));
                    break;
                case StatusAprovacao.Recusado:
                    conversa.CON_ETAPA = EtapaConversa.AguardandoAprovacao;
                    conversa.CON_ULTIMA_MENSAGEM = MarcaRecusado;
                    await _conversaRepository.Atualizar(conversa);
                    await Responder(conversa.CON_TELEFONE, MensagensBot.CadastroRecusado(cliente.CLI_MOTIVO_RECUSA ?? "não informado"));
                    break;
                default:
                    conversa.CON_ETAPA = EtapaConversa.AguardandoAprovacao;
                    await _conversaRepository.Atualizar(conversa);
                    await Responder(conversa.CON_TELEFONE, MensagensBot.AindaEmAnalise);
                    break;
            }
        }
```

`ProcessarEmail` — ao final: `CON_ETAPA = EtapaConversa.AguardandoCep`, `CON_ULTIMA_MENSAGEM = null` e responder `MensagensBot.PedirCep`.

Novos handlers:

```csharp
        private async Task ProcessarCep(Conversa conversa, string texto)
        {
            var cep = ViaCepService.Normalizar(texto);
            if (cep == null)
            {
                await Responder(conversa.CON_TELEFONE, MensagensBot.CepInvalido);
                return;
            }
            var refazendo = EnderecoParcial.De(conversa.CON_ULTIMA_MENSAGEM).Refazendo;
            var r = await _cep.ConsultarAsync(cep);
            if (r.Situacao == SituacaoCep.NaoEncontrado)
            {
                await Responder(conversa.CON_TELEFONE, MensagensBot.CepNaoEncontrado);
                return;
            }
            var endereco = r.Endereco ?? new EnderecoParcial { Cep = cep };
            endereco.Refazendo = refazendo;
            conversa.CON_ULTIMA_MENSAGEM = endereco.ParaJson();
            conversa.CON_ETAPA = EtapaConversa.AguardandoNumero;
            await _conversaRepository.Atualizar(conversa);
            await Responder(conversa.CON_TELEFONE, r.Situacao == SituacaoCep.Encontrado
                ? MensagensBot.PedirNumero(endereco)
                : MensagensBot.PedirNumeroERua);
        }

        private async Task ProcessarNumero(Conversa conversa, string texto)
        {
            texto = texto.Trim();
            if (texto.Length is 0 or > 120)
            {
                await Responder(conversa.CON_TELEFONE, MensagensBot.NumeroInvalido);
                return;
            }
            var endereco = EnderecoParcial.De(conversa.CON_ULTIMA_MENSAGEM);
            if (string.IsNullOrEmpty(endereco.Logradouro))
            {
                // ViaCEP estava fora: o texto inteiro é "rua número, complemento"
                endereco.Logradouro = texto;
                endereco.Numero = "";
                endereco.Complemento = "";
            }
            else
            {
                (endereco.Numero, endereco.Complemento) = EnderecoParcial.SepararNumero(texto);
            }
            conversa.CON_ULTIMA_MENSAGEM = endereco.ParaJson();
            conversa.CON_ETAPA = EtapaConversa.AguardandoFotoFachada;
            await _conversaRepository.Atualizar(conversa);
            await Responder(conversa.CON_TELEFONE, MensagensBot.PedirFotoFachada);
        }

        private async Task ProcessarEmAnalise(Conversa conversa, string texto)
        {
            if (conversa.CON_ULTIMA_MENSAGEM == MarcaRecusado)
            {
                switch (texto.Trim())
                {
                    case "1":
                        conversa.CON_ETAPA = EtapaConversa.AguardandoCep;
                        conversa.CON_ULTIMA_MENSAGEM = MarcaRefazendo;
                        await _conversaRepository.Atualizar(conversa);
                        await Responder(conversa.CON_TELEFONE, MensagensBot.PedirCep);
                        return;
                    case "2":
                        await Responder(conversa.CON_TELEFONE, MensagensBot.AtendenteVaiFalar);
                        return;
                    default:
                        await Responder(conversa.CON_TELEFONE, MensagensBot.OpcaoRecusaInvalida);
                        return;
                }
            }
            var chave = $"aviso-analise:{conversa.CON_TELEFONE}";
            if (_cache.TryGetValue(chave, out _))
                return;
            _cache.Set(chave, true, JanelaAvisoAnalise);
            await Responder(conversa.CON_TELEFONE, MensagensBot.AindaEmAnalise);
        }
```

(`MarcaRefazendo` desserializa como `EnderecoParcial { Refazendo = true }`, então `ProcessarCep` preserva a marca.)

`ProcessarFotoFachada` — depois de baixar e validar a foto (código atual), montar o cliente com o endereço e decidir criar/refazer:

```csharp
            var endereco = EnderecoParcial.De(conversa.CON_ULTIMA_MENSAGEM);
            var cliente = new Cliente
            {
                CLI_CODIGO = conversa.CON_CLICODIGO ?? 0,
                CLI_NOME = conversa.CON_NOME,
                CLI_EMAIL = conversa.CON_EMAIL,
                CLI_TELEFONE = NormalizarTelefoneCliente(conversa.CON_TELEFONE),
                CLI_CPFCNPJ = conversa.CON_CPF,
                CLI_CEP = endereco.Cep, CLI_LOGRADOURO = endereco.Logradouro, CLI_NUMERO = endereco.Numero,
                CLI_COMPLEMENTO = endereco.Complemento, CLI_BAIRRO = endereco.Bairro, CLI_CIDADE = endereco.Cidade, CLI_UF = endereco.Uf
            };
            // ... foto montada como hoje ...
            try
            {
                if (endereco.Refazendo && conversa.CON_CLICODIGO.HasValue)
                {
                    await _clienteService.RefazerCadastroAsync(cliente, foto);
                }
                else
                {
                    conversa.CON_CLICODIGO = await _clienteService.CreateClienteComFotoAsync(cliente, foto);
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Falha ao gravar cadastro com foto para {Telefone}", conversa.CON_TELEFONE);
                await Responder(conversa.CON_TELEFONE, MensagensBot.ErroAoFinalizarCadastro);
                return;
            }

            conversa.CON_ETAPA = EtapaConversa.AguardandoAprovacao;
            conversa.CON_ULTIMA_MENSAGEM = null;
            await _conversaRepository.Atualizar(conversa);
            await Responder(conversa.CON_TELEFONE, MensagensBot.CadastroEmAnalise);
```

O bloco inicial "cliente já gravado numa tentativa anterior" (`BuscaPorCpf` existente) deve ser **pulado quando `endereco.Refazendo`** (o cliente existe por definição) e, quando não é refazer, levar a `AguardandoAprovacao` + `CadastroEmAnalise` (em vez de `MenuCliente` + `CadastroConcluido`). Ajustar o teste existente que cobria esse caso para esperar `AguardandoAprovacao`.

- [ ] **Step 5:** `dotnet test --filter BotServiceTests` → PASS (ajustar testes antigos de cadastro que esperavam `CadastroConcluido`/`MenuCliente` após a foto: agora `CadastroEmAnalise`/`AguardandoAprovacao`).
- [ ] **Step 6: Commit** `git commit -am "feat: cadastro com CEP e número fica em análise; cliente recusado pode refazer"`

---

### Task 8: BotService — menu, link do catálogo, confirmação e reabertura

**Files:**
- Modify: `Services/BotService.cs`, `Services/MensagensBot.cs` (remover textos antigos)
- Test: `API_WHATSAPP_SELLER.Tests/Services/BotServiceTests.cs`

- [ ] **Step 1: Testes que falham**

```csharp
        private Conversa ConversaNoMenu()
        {
            var c = NovaConversa(EtapaConversa.MenuCliente);
            c.CON_CLICODIGO = 9;
            _conversaRepositoryMock.Setup(r => r.BuscaPorTelefone(c.CON_TELEFONE)).ReturnsAsync(c);
            return c;
        }

        [Fact]
        public async Task Menu1_EnviaLinkDoCatalogo()
        {
            var c = ConversaNoMenu();
            _integBlindMock.Setup(i => i.GerarLinkCatalogoAsync(9, null)).ReturnsAsync(new LinkCatalogo(SituacaoLink.Ok, "https://cat/c/x"));

            await Enviar(c.CON_TELEFONE, "1");

            _envioServiceMock.Verify(e => e.EnviarMensagem(c.CON_TELEFONE, MensagensBot.LinkCatalogo("https://cat/c/x")), Times.Once);
            c.CON_ETAPA.Should().Be(EtapaConversa.MenuCliente);
        }

        [Theory]
        [InlineData(SituacaoLink.ClienteSemAcesso)]
        [InlineData(SituacaoLink.Falha)]
        public async Task Menu1_SemLink(SituacaoLink situacao)
        {
            var c = ConversaNoMenu();
            _integBlindMock.Setup(i => i.GerarLinkCatalogoAsync(9, null)).ReturnsAsync(new LinkCatalogo(situacao, null));

            await Enviar(c.CON_TELEFONE, "1");

            var esperado = situacao == SituacaoLink.Falha ? MensagensBot.CatalogoFalha : MensagensBot.CatalogoIndisponivel;
            _envioServiceMock.Verify(e => e.EnviarMensagem(c.CON_TELEFONE, esperado), Times.Once);
        }

        [Fact]
        public async Task Menu2_ListaUltimosPedidos()
        {
            var c = ConversaNoMenu();
            var pedidos = new List<PedidoResumo> { new() { PED_CODIGO = 42, PED_DATA_PEDIDO = new DateTime(2026, 11, 9), PED_BLING_SITUACAO = "Em aberto" } };
            _pedidosCatalogoMock.Setup(p => p.UltimosAsync(9, 5)).ReturnsAsync(pedidos);

            await Enviar(c.CON_TELEFONE, "2");

            _envioServiceMock.Verify(e => e.EnviarMensagem(c.CON_TELEFONE, MensagensBot.MeusPedidos(pedidos)), Times.Once);
        }

        private Conversa ConversaConfirmando()
        {
            var c = NovaConversa(EtapaConversa.AguardandoConfirmacaoPedido);
            c.CON_CLICODIGO = 9;
            c.CON_PEDCODIGO = 42;
            _conversaRepositoryMock.Setup(r => r.BuscaPorTelefone(c.CON_TELEFONE)).ReturnsAsync(c);
            return c;
        }

        [Fact]
        public async Task Confirmacao1_ConfirmaEVoltaAoMenu()
        {
            var c = ConversaConfirmando();
            _pedidosCatalogoMock.Setup(p => p.ConfirmarAsync(42, 9)).ReturnsAsync(true);

            await Enviar(c.CON_TELEFONE, "1");

            c.CON_ETAPA.Should().Be(EtapaConversa.MenuCliente);
            c.CON_PEDCODIGO.Should().BeNull();
            _envioServiceMock.Verify(e => e.EnviarMensagem(c.CON_TELEFONE, MensagensBot.PedidoConfirmado), Times.Once);
        }

        [Fact]
        public async Task Confirmacao1_PedidoExpirado()
        {
            var c = ConversaConfirmando();
            _pedidosCatalogoMock.Setup(p => p.ConfirmarAsync(42, 9)).ReturnsAsync(false);

            await Enviar(c.CON_TELEFONE, "1");

            c.CON_ETAPA.Should().Be(EtapaConversa.MenuCliente);
            _envioServiceMock.Verify(e => e.EnviarMensagem(c.CON_TELEFONE, MensagensBot.PedidoIndisponivel), Times.Once);
        }

        [Fact]
        public async Task Confirmacao2_EnviaLinkDeAlteracaoEFicaNaEtapa()
        {
            var c = ConversaConfirmando();
            _integBlindMock.Setup(i => i.GerarLinkCatalogoAsync(9, 42)).ReturnsAsync(new LinkCatalogo(SituacaoLink.Ok, "https://cat/c/y"));

            await Enviar(c.CON_TELEFONE, "2");

            c.CON_ETAPA.Should().Be(EtapaConversa.AguardandoConfirmacaoPedido);
            _envioServiceMock.Verify(e => e.EnviarMensagem(c.CON_TELEFONE, MensagensBot.LinkAlterar("https://cat/c/y")), Times.Once);
        }

        [Fact]
        public async Task Confirmacao3_Cancela()
        {
            var c = ConversaConfirmando();
            _pedidosCatalogoMock.Setup(p => p.CancelarAsync(42, 9)).ReturnsAsync(true);

            await Enviar(c.CON_TELEFONE, "3");

            c.CON_ETAPA.Should().Be(EtapaConversa.MenuCliente);
            _envioServiceMock.Verify(e => e.EnviarMensagem(c.CON_TELEFONE, MensagensBot.PedidoCancelado), Times.Once);
        }

        [Theory]
        [InlineData(EtapaConversa.AguardandoAprovacao)]
        [InlineData(EtapaConversa.AguardandoConfirmacaoPedido)]
        public async Task Reabrir_PreservaEtapasQueEsperamAlgo(EtapaConversa etapa)
        {
            var c = NovaConversa(etapa);
            c.CON_STATUS = StatusConversa.Finalizada;
            c.CON_CLICODIGO = 9;
            _conversaRepositoryMock.Setup(r => r.BuscaPorTelefone(c.CON_TELEFONE)).ReturnsAsync(c);

            await Enviar(c.CON_TELEFONE, "oi");

            c.CON_STATUS.Should().Be(StatusConversa.Ativa);
            c.CON_ETAPA.Should().Be(etapa);
        }
```

- [ ] **Step 2:** `dotnet test --filter BotServiceTests` → FAIL.

- [ ] **Step 3: Implementar**

```csharp
        private async Task ProcessarMenu(Conversa conversa, string opcao)
        {
            if (!conversa.CON_CLICODIGO.HasValue)
            {
                conversa.CON_ETAPA = EtapaConversa.AguardandoCpf;
                await _conversaRepository.Atualizar(conversa);
                await Responder(conversa.CON_TELEFONE, MensagensBot.ErroIdentificacaoCliente);
                return;
            }
            if (conversa.CON_ETAPA != EtapaConversa.MenuCliente)
            {
                conversa.CON_ETAPA = EtapaConversa.MenuCliente; // etapa antiga (pedido por texto) cai no menu
                await _conversaRepository.Atualizar(conversa);
            }
            switch (opcao.Trim())
            {
                case "1":
                    await EnviarLink(conversa, null);
                    break;
                case "2":
                    var pedidos = await _pedidosCatalogo.UltimosAsync(conversa.CON_CLICODIGO.Value, 5);
                    await Responder(conversa.CON_TELEFONE, MensagensBot.MeusPedidos(pedidos));
                    break;
                default:
                    await Responder(conversa.CON_TELEFONE, MensagensBot.OpcaoInvalida);
                    break;
            }
        }

        private async Task EnviarLink(Conversa conversa, int? pedidoAlterar)
        {
            var link = await _integBlind.GerarLinkCatalogoAsync(conversa.CON_CLICODIGO!.Value, pedidoAlterar);
            var texto = link.Situacao switch
            {
                SituacaoLink.Ok when pedidoAlterar.HasValue => MensagensBot.LinkAlterar(link.Url!),
                SituacaoLink.Ok => MensagensBot.LinkCatalogo(link.Url!),
                SituacaoLink.ClienteSemAcesso => MensagensBot.CatalogoIndisponivel,
                _ => MensagensBot.CatalogoFalha
            };
            if (link.Situacao == SituacaoLink.ClienteSemAcesso)
                _logger.LogWarning("IntegBlind recusou link para o cliente {Cliente}", conversa.CON_CLICODIGO);
            await Responder(conversa.CON_TELEFONE, texto);
        }

        private async Task ProcessarConfirmacao(Conversa conversa, string opcao)
        {
            if (!conversa.CON_PEDCODIGO.HasValue || !conversa.CON_CLICODIGO.HasValue)
            {
                await VoltarAoMenu(conversa, MensagensBot.PedidoIndisponivel);
                return;
            }
            var pedido = conversa.CON_PEDCODIGO.Value;
            var cliente = conversa.CON_CLICODIGO.Value;
            switch (opcao.Trim())
            {
                case "1":
                    var confirmado = await _pedidosCatalogo.ConfirmarAsync(pedido, cliente);
                    await VoltarAoMenu(conversa, confirmado ? MensagensBot.PedidoConfirmado : MensagensBot.PedidoIndisponivel);
                    break;
                case "2":
                    await EnviarLink(conversa, pedido);
                    break;
                case "3":
                    var cancelado = await _pedidosCatalogo.CancelarAsync(pedido, cliente);
                    await VoltarAoMenu(conversa, cancelado ? MensagensBot.PedidoCancelado : MensagensBot.PedidoIndisponivel);
                    break;
                default:
                    await Responder(conversa.CON_TELEFONE, MensagensBot.OpcaoConfirmacaoInvalida);
                    break;
            }
        }

        private async Task VoltarAoMenu(Conversa conversa, string mensagem)
        {
            conversa.CON_ETAPA = EtapaConversa.MenuCliente;
            conversa.CON_PEDCODIGO = null;
            await _conversaRepository.Atualizar(conversa);
            await Responder(conversa.CON_TELEFONE, mensagem);
        }
```

`ReabrirConversa` — no início:

```csharp
            conversa.CON_STATUS = StatusConversa.Ativa;
            if (conversa.CON_ETAPA is EtapaConversa.AguardandoAprovacao or EtapaConversa.AguardandoConfirmacaoPedido)
            {
                await _conversaRepository.Atualizar(conversa);
                await ProcessarMensagemNaEtapa(conversa, string.Empty); // reapresenta: análise → aviso; confirmação → opções
                return;
            }
```

Implementar `ProcessarMensagemNaEtapa` só com os dois casos (texto vazio): análise chama `ProcessarEmAnalise(conversa, "")`; confirmação responde `MensagensBot.OpcaoConfirmacaoInvalida`.

Remover `ProcessarNovoPedido`, `ProcessarAcompanhamentoPedido` e a dependência `IPedidoService` do `BotService`. Remover de `MensagensBot` os textos listados na Task 6 que ficaram sem uso (o compilador aponta).

- [ ] **Step 4:** `dotnet test` (suíte inteira) → PASS.
- [ ] **Step 5: Commit** `git commit -am "feat: menu envia link do catálogo, confirmação do pedido e acompanhamento pelo status do Bling"`

---

### Task 9: Outbox — repositório e processador de eventos

**Files:**
- Create: `Interfaces/IEventoBotRepository.cs`, `Repository/EventoBotRepository.cs`, `Services/EventoBotProcessor.cs`
- Test: `API_WHATSAPP_SELLER.Tests/Services/EventoBotProcessorTests.cs`

- [ ] **Step 1: Interface**

```csharp
using API_WHATSAPP_SELLER.Models;

namespace API_WHATSAPP_SELLER.Interfaces
{
    public interface IEventoBotRepository
    {
        Task<List<EventoBot>> PendentesAsync(int limite);
        Task MarcarProcessadoAsync(long id);
        // Incrementa tentativas; com maxTentativas atingido vira 'falha'.
        Task MarcarErroAsync(long id, string erro, int maxTentativas);
    }
}
```

- [ ] **Step 2: Repositório**

```csharp
using API_WHATSAPP_SELLER.Interfaces;
using API_WHATSAPP_SELLER.Models;
using Dapper;
using MySqlConnector;

namespace API_WHATSAPP_SELLER.Repository
{
    // Uma instância do seller por vez consome o outbox (deploy com 1 réplica).
    // Com mais réplicas, trocar PendentesAsync por reserva com FOR UPDATE SKIP LOCKED.
    public class EventoBotRepository : IEventoBotRepository
    {
        private readonly IConfiguration _configuration;

        public EventoBotRepository(IConfiguration configuration) => _configuration = configuration;

        private MySqlConnection Connection() => new(_configuration.GetConnectionString("WppSellerDB"));

        public async Task<List<EventoBot>> PendentesAsync(int limite)
        {
            const string sql = @"
                SELECT IBEB_Codigo, IBEB_Tipo, IBEB_Cli_Codigo, CAST(IBEB_Payload AS CHAR) AS IBEB_Payload, IBEB_Tentativas
                FROM tb_Integ_Bling_Evento_Bot
                WHERE IBEB_Status = 'pendente'
                ORDER BY IBEB_Codigo
                LIMIT @limite";
            await using var conn = Connection();
            return (await conn.QueryAsync<EventoBot>(sql, new { limite })).ToList();
        }

        public async Task MarcarProcessadoAsync(long id)
        {
            const string sql = @"UPDATE tb_Integ_Bling_Evento_Bot
                SET IBEB_Status = 'processado', IBEB_Processado_Em = NOW() WHERE IBEB_Codigo = @id";
            await using var conn = Connection();
            await conn.ExecuteAsync(sql, new { id });
        }

        public async Task MarcarErroAsync(long id, string erro, int maxTentativas)
        {
            const string sql = @"UPDATE tb_Integ_Bling_Evento_Bot
                SET IBEB_Tentativas = IBEB_Tentativas + 1,
                    IBEB_Ultimo_Erro = @erro,
                    IBEB_Status = IF(IBEB_Tentativas >= @maxTentativas, 'falha', 'pendente')
                WHERE IBEB_Codigo = @id";
            await using var conn = Connection();
            await conn.ExecuteAsync(sql, new { id, erro, maxTentativas });
        }
    }
}
```

No MySQL o `SET` avalia da esquerda para a direita: na linha do status, `IBEB_Tentativas` já está incrementado — por isso a comparação é sem `+ 1`.

- [ ] **Step 3: Testes que falham** — `EventoBotProcessorTests.cs`

```csharp
using API_WHATSAPP_SELLER.Interfaces;
using API_WHATSAPP_SELLER.Models;
using API_WHATSAPP_SELLER.Models.Enum;
using API_WHATSAPP_SELLER.Services;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;

namespace API_WHATSAPP_SELLER.Tests.Services
{
    public class EventoBotProcessorTests
    {
        private readonly Mock<IConversaRepository> _conversas = new();
        private readonly Mock<IClienteRepository> _clientes = new();
        private readonly Mock<IPedidoCatalogoRepository> _pedidos = new();
        private readonly Mock<IEnvioMensagemService> _envio = new();
        private readonly EventoBotProcessor _sut;
        private readonly Conversa _conversa = new() { CON_CODIGO = 1, CON_TELEFONE = "whatsapp:+5555999990000", CON_CLICODIGO = 9 };

        public EventoBotProcessorTests()
        {
            _conversas.Setup(c => c.BuscaPorCliente(9)).ReturnsAsync(_conversa);
            _sut = new EventoBotProcessor(_conversas.Object, _clientes.Object, _pedidos.Object, _envio.Object,
                NullLogger<EventoBotProcessor>.Instance);
        }

        private static EventoBot Evento(string tipo, string payload) =>
            new() { IBEB_Codigo = 1, IBEB_Tipo = tipo, IBEB_Cli_Codigo = 9, IBEB_Payload = payload };

        [Fact]
        public async Task Aprovado_VaiParaMenuEAvisa()
        {
            _conversa.CON_ETAPA = EtapaConversa.AguardandoAprovacao;
            await _sut.ProcessarAsync(Evento(TipoEventoBot.CadastroAprovado, "{\"distribuidora\":\"Santo Ângelo\"}"));

            _conversa.CON_ETAPA.Should().Be(EtapaConversa.MenuCliente);
            _envio.Verify(e => e.EnviarMensagem(_conversa.CON_TELEFONE, MensagensBot.CadastroAprovado("Santo Ângelo")), Times.Once);
        }

        [Fact]
        public async Task Recusado_MarcaEOferecOpcoes()
        {
            _conversa.CON_ETAPA = EtapaConversa.AguardandoAprovacao;
            await _sut.ProcessarAsync(Evento(TipoEventoBot.CadastroRecusado, "{\"motivo\":\"CNPJ baixado\"}"));

            _conversa.CON_ULTIMA_MENSAGEM.Should().Be(BotService.MarcaRecusado);
            _envio.Verify(e => e.EnviarMensagem(_conversa.CON_TELEFONE, MensagensBot.CadastroRecusado("CNPJ baixado")), Times.Once);
        }

        [Fact]
        public async Task Confirmacao_GuardaPedidoECancelaAnterior()
        {
            _conversa.CON_ETAPA = EtapaConversa.AguardandoConfirmacaoPedido;
            _conversa.CON_PEDCODIGO = 41;
            var payload = "{\"pedido\":42,\"total\":12,\"itens\":[{\"nome\":\"Picolé\",\"quantidade\":2,\"preco\":6,\"disponivel\":2,\"reserva\":0}]}";

            await _sut.ProcessarAsync(Evento(TipoEventoBot.PedidoAguardandoConfirmacao, payload));

            _pedidos.Verify(p => p.CancelarAsync(41, 9), Times.Once);
            _conversa.CON_ETAPA.Should().Be(EtapaConversa.AguardandoConfirmacaoPedido);
            _conversa.CON_PEDCODIGO.Should().Be(42);
            _envio.Verify(e => e.EnviarMensagem(_conversa.CON_TELEFONE, It.Is<string>(t => t.Contains("nº 42"))), Times.Once);
        }

        [Fact]
        public async Task Expirado_SoMudaEtapaSeForOPedidoAtual()
        {
            _conversa.CON_ETAPA = EtapaConversa.AguardandoConfirmacaoPedido;
            _conversa.CON_PEDCODIGO = 50;
            await _sut.ProcessarAsync(Evento(TipoEventoBot.PedidoExpirado, "{\"pedido\":42}"));
            _conversa.CON_ETAPA.Should().Be(EtapaConversa.AguardandoConfirmacaoPedido);

            await _sut.ProcessarAsync(Evento(TipoEventoBot.PedidoExpirado, "{\"pedido\":50}"));
            _conversa.CON_ETAPA.Should().Be(EtapaConversa.MenuCliente);
            _conversa.CON_PEDCODIGO.Should().BeNull();
        }

        [Fact]
        public async Task StatusEReserva_SoEnviamMensagem()
        {
            await _sut.ProcessarAsync(Evento(TipoEventoBot.PedidoStatus, "{\"pedido\":42,\"tipo\":\"normal\",\"numeroBling\":\"1234\",\"situacao\":\"Em aberto\"}"));
            await _sut.ProcessarAsync(Evento(TipoEventoBot.ReservaDisponivel, "{\"pedido\":43,\"numeroBling\":\"1235\",\"itens\":[{\"nome\":\"Sorvete\",\"quantidade\":4}]}"));

            _envio.Verify(e => e.EnviarMensagem(_conversa.CON_TELEFONE, "📦 Pedido *nº 1234*: Em aberto"), Times.Once);
            _envio.Verify(e => e.EnviarMensagem(_conversa.CON_TELEFONE, It.Is<string>(t => t.Contains("1235") && t.Contains("4x Sorvete"))), Times.Once);
            _conversas.Verify(c => c.Atualizar(It.IsAny<Conversa>()), Times.Never);
        }

        [Fact]
        public async Task SemConversa_UsaTelefoneDoClienteECriaConversa()
        {
            _conversas.Setup(c => c.BuscaPorCliente(9)).ReturnsAsync((Conversa?)null);
            _clientes.Setup(c => c.GetByCodigoAsync(9)).ReturnsAsync(new Cliente { CLI_CODIGO = 9, CLI_TELEFONE = "55999990000" });

            await _sut.ProcessarAsync(Evento(TipoEventoBot.PedidoStatus, "{\"pedido\":42,\"tipo\":\"normal\",\"numeroBling\":\"1\",\"situacao\":\"X\"}"));

            _conversas.Verify(c => c.Criar(It.Is<Conversa>(x => x.CON_TELEFONE == "whatsapp:+5555999990000" && x.CON_CLICODIGO == 9)), Times.Once);
            _envio.Verify(e => e.EnviarMensagem("whatsapp:+5555999990000", It.IsAny<string>()), Times.Once);
        }

        [Fact]
        public async Task TipoDesconhecidoLanca()
        {
            await FluentActions.Invoking(() => _sut.ProcessarAsync(Evento("xyz", "{}"))).Should().ThrowAsync<InvalidOperationException>();
        }
    }
}
```

`Criar` grava `CON_CLICODIGO`? Hoje o `INSERT` de `ConversaRepository.Criar` não inclui `CON_CLICODIGO` — acrescentar a coluna `CON_CLICODIGO` (e `@CON_CLICODIGO`) ao `INSERT` nesta task.

- [ ] **Step 4:** `dotnet test --filter EventoBotProcessorTests` → FAIL.

- [ ] **Step 5: `EventoBotProcessor.cs`**

```csharp
using API_WHATSAPP_SELLER.Interfaces;
using API_WHATSAPP_SELLER.Models;
using API_WHATSAPP_SELLER.Models.Enum;

namespace API_WHATSAPP_SELLER.Services
{
    // Aplica um evento do outbox: muda a etapa da conversa (quando o evento
    // pede) e envia a mensagem. Grava a conversa ANTES de enviar: se o envio
    // falhar, o evento volta para retry e o reenvio é idempotente.
    public class EventoBotProcessor
    {
        private readonly IConversaRepository _conversas;
        private readonly IClienteRepository _clientes;
        private readonly IPedidoCatalogoRepository _pedidos;
        private readonly IEnvioMensagemService _envio;
        private readonly ILogger<EventoBotProcessor> _logger;

        public EventoBotProcessor(IConversaRepository conversas, IClienteRepository clientes, IPedidoCatalogoRepository pedidos,
            IEnvioMensagemService envio, ILogger<EventoBotProcessor> logger)
        {
            _conversas = conversas;
            _clientes = clientes;
            _pedidos = pedidos;
            _envio = envio;
            _logger = logger;
        }

        public async Task ProcessarAsync(EventoBot ev)
        {
            var conversa = await ConversaDoCliente(ev.IBEB_Cli_Codigo);
            string mensagem;
            switch (ev.IBEB_Tipo)
            {
                case TipoEventoBot.CadastroAprovado:
                    var aprovado = ev.Payload<PayloadAprovado>();
                    if (conversa.CON_ETAPA == EtapaConversa.AguardandoAprovacao)
                    {
                        conversa.CON_ETAPA = EtapaConversa.MenuCliente;
                        conversa.CON_ULTIMA_MENSAGEM = null;
                        await _conversas.Atualizar(conversa);
                    }
                    mensagem = MensagensBot.CadastroAprovado(aprovado.Distribuidora);
                    break;

                case TipoEventoBot.CadastroRecusado:
                    var recusado = ev.Payload<PayloadRecusado>();
                    conversa.CON_ETAPA = EtapaConversa.AguardandoAprovacao;
                    conversa.CON_ULTIMA_MENSAGEM = BotService.MarcaRecusado;
                    await _conversas.Atualizar(conversa);
                    mensagem = MensagensBot.CadastroRecusado(recusado.Motivo);
                    break;

                case TipoEventoBot.PedidoAguardandoConfirmacao:
                    var confirmacao = ev.Payload<PayloadConfirmacao>();
                    if (conversa.CON_PEDCODIGO is { } anterior && anterior != confirmacao.Pedido)
                        await _pedidos.CancelarAsync(anterior, ev.IBEB_Cli_Codigo);
                    conversa.CON_ETAPA = EtapaConversa.AguardandoConfirmacaoPedido;
                    conversa.CON_PEDCODIGO = confirmacao.Pedido;
                    await _conversas.Atualizar(conversa);
                    mensagem = MensagensBot.ResumoPedido(confirmacao);
                    break;

                case TipoEventoBot.PedidoStatus:
                    mensagem = MensagensBot.StatusPedidoBling(ev.Payload<PayloadStatus>());
                    break;

                case TipoEventoBot.ReservaDisponivel:
                    mensagem = MensagensBot.ReservaDisponivel(ev.Payload<PayloadReserva>());
                    break;

                case TipoEventoBot.PedidoExpirado:
                    var expirado = ev.Payload<PayloadExpirado>();
                    if (conversa.CON_PEDCODIGO == expirado.Pedido)
                    {
                        conversa.CON_ETAPA = EtapaConversa.MenuCliente;
                        conversa.CON_PEDCODIGO = null;
                        await _conversas.Atualizar(conversa);
                    }
                    mensagem = MensagensBot.PedidoExpirado(expirado.Pedido);
                    break;

                default:
                    throw new InvalidOperationException($"tipo de evento desconhecido: {ev.IBEB_Tipo}");
            }
            // Conversa Finalizada (ticket fechado) recebe a mensagem e continua Finalizada.
            await _envio.EnviarMensagem(conversa.CON_TELEFONE, mensagem);
        }

        private async Task<Conversa> ConversaDoCliente(int clienteId)
        {
            var conversa = await _conversas.BuscaPorCliente(clienteId);
            if (conversa != null)
                return conversa;

            var cliente = await _clientes.GetByCodigoAsync(clienteId)
                ?? throw new InvalidOperationException($"cliente {clienteId} não existe");
            conversa = new Conversa
            {
                CON_TELEFONE = $"whatsapp:+55{cliente.CLI_TELEFONE}",
                CON_CLICODIGO = clienteId,
                CON_ETAPA = EtapaConversa.MenuCliente,
                CON_STATUS = StatusConversa.Finalizada
            };
            await _conversas.Criar(conversa);
            return await _conversas.BuscaPorCliente(clienteId) ?? conversa;
        }
    }
}
```

O formato `whatsapp:+55<CLI_TELEFONE>` é o mesmo que a central envia em `From` (o `BotService.NormalizarTelefoneCliente` faz o caminho inverso).

- [ ] **Step 6:** `dotnet test --filter EventoBotProcessorTests` → PASS.
- [ ] **Step 7: Commit** `git add -A API_WHATSAPP_SELLER API_WHATSAPP_SELLER.Tests && git commit -m "feat: processa eventos do IntegBlind (aprovação, recusa, confirmação, status, reserva, expiração)"`

---

### Task 10: Worker, DI e configuração

**Files:**
- Create: `Services/EventoBotWorker.cs`
- Modify: `Program.cs`, `appsettings.json`
- Test: `API_WHATSAPP_SELLER.Tests/Services/EventoBotWorkerTests.cs`

- [ ] **Step 1: Teste que falha**

```csharp
using API_WHATSAPP_SELLER.Interfaces;
using API_WHATSAPP_SELLER.Models;
using API_WHATSAPP_SELLER.Services;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;

namespace API_WHATSAPP_SELLER.Tests.Services
{
    public class EventoBotWorkerTests
    {
        [Fact]
        public async Task Ciclo_ProcessaEMarcaOuRegistraErro()
        {
            var repo = new Mock<IEventoBotRepository>();
            repo.Setup(r => r.PendentesAsync(50)).ReturnsAsync(new List<EventoBot>
            {
                new() { IBEB_Codigo = 1, IBEB_Tipo = TipoEventoBot.PedidoStatus, IBEB_Cli_Codigo = 9 },
                new() { IBEB_Codigo = 2, IBEB_Tipo = "xyz", IBEB_Cli_Codigo = 9 }
            });
            var processados = new List<long>();
            Task Processar(EventoBot ev)
            {
                if (ev.IBEB_Tipo == "xyz") throw new InvalidOperationException("tipo desconhecido");
                processados.Add(ev.IBEB_Codigo);
                return Task.CompletedTask;
            }

            await EventoBotWorker.RodarCicloAsync(repo.Object, Processar, NullLogger.Instance);

            processados.Should().Equal(1);
            repo.Verify(r => r.MarcarProcessadoAsync(1), Times.Once);
            repo.Verify(r => r.MarcarErroAsync(2, "tipo desconhecido", EventoBotWorker.MaxTentativas), Times.Once);
        }
    }
}
```

- [ ] **Step 2:** `dotnet test --filter EventoBotWorkerTests` → FAIL.

- [ ] **Step 3: `EventoBotWorker.cs`**

```csharp
using API_WHATSAPP_SELLER.Interfaces;
using API_WHATSAPP_SELLER.Models;
using Microsoft.Extensions.Options;

namespace API_WHATSAPP_SELLER.Services
{
    public class EventoBotWorker : BackgroundService
    {
        public const int MaxTentativas = 5;
        private const int Lote = 50;

        private readonly IServiceScopeFactory _scopes;
        private readonly ILogger<EventoBotWorker> _logger;
        private readonly TimeSpan _intervalo;

        public EventoBotWorker(IServiceScopeFactory scopes, IOptions<EventoBotSettings> options, ILogger<EventoBotWorker> logger)
        {
            _scopes = scopes;
            _logger = logger;
            _intervalo = TimeSpan.FromSeconds(Math.Max(1, options.Value.IntervaloSegundos));
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    using var scope = _scopes.CreateScope();
                    var repo = scope.ServiceProvider.GetRequiredService<IEventoBotRepository>();
                    var processor = scope.ServiceProvider.GetRequiredService<EventoBotProcessor>();
                    await RodarCicloAsync(repo, processor.ProcessarAsync, _logger);
                }
                catch (Exception ex)
                {
                    // Banco fora etc.: tenta de novo no próximo intervalo.
                    _logger.LogError(ex, "Ciclo do outbox de eventos falhou");
                }
                await Task.Delay(_intervalo, stoppingToken);
            }
        }

        public static async Task RodarCicloAsync(IEventoBotRepository repo, Func<EventoBot, Task> processar, ILogger logger)
        {
            foreach (var ev in await repo.PendentesAsync(Lote))
            {
                try
                {
                    await processar(ev);
                    await repo.MarcarProcessadoAsync(ev.IBEB_Codigo);
                }
                catch (Exception ex)
                {
                    logger.LogError(ex, "Evento {Id} ({Tipo}) falhou", ev.IBEB_Codigo, ev.IBEB_Tipo);
                    await repo.MarcarErroAsync(ev.IBEB_Codigo, ex.Message, MaxTentativas);
                }
            }
        }
    }
}
```

- [ ] **Step 4: `Program.cs`** — acrescentar após os repositórios existentes:

```csharp
builder.Services.AddScoped<IPedidoCatalogoRepository, PedidoCatalogoRepository>();
builder.Services.AddScoped<IEventoBotRepository, EventoBotRepository>();
builder.Services.AddScoped<EventoBotProcessor>();

builder.Services.AddOptions<IntegBlindSettings>()
    .Bind(builder.Configuration.GetSection("IntegBlind"))
    .Validate(s => s.EhValido(), "IntegBlind__Url e IntegBlind__Secret são obrigatórios.")
    .ValidateOnStart();
builder.Services.Configure<EventoBotSettings>(builder.Configuration.GetSection("EventoBot"));

builder.Services.AddHttpClient<IIntegBlindClient, IntegBlindClient>(c => c.Timeout = TimeSpan.FromSeconds(10));
builder.Services.AddHttpClient<ICepService, ViaCepService>(c =>
{
    c.BaseAddress = new Uri("https://viacep.com.br/");
    c.Timeout = TimeSpan.FromSeconds(5);
});
builder.Services.AddHostedService<EventoBotWorker>();
```

Remover `builder.Services.AddScoped<IPedidoService, PedidoService>();` **só se** nenhum controller usar (`PedidoController` usa — manter).

- [ ] **Step 5: `appsettings.json`** — acrescentar:

```json
  "IntegBlind": {
    "Url": "http://localhost:8080",
    "Secret": "TROCAR"
  },
  "EventoBot": {
    "IntervaloSegundos": 5
  },
```

- [ ] **Step 6:** `dotnet test` (tudo) → PASS; `dotnet build` → OK. Subir local (`dotnet run --project API_WHATSAPP_SELLER`) e conferir no log que o worker roda sem erro de DI.
- [ ] **Step 7: Commit** `git add -A API_WHATSAPP_SELLER API_WHATSAPP_SELLER.Tests && git commit -m "feat: worker do outbox de eventos e configuração do IntegBlind"`

---

### Task 11: Teste ponta a ponta manual e deploy

- [ ] **Step 1: Ambiente** — IntegBlind rodando local com `admin_secret` igual a `IntegBlind:Secret`; seller com `ConnectionStrings:WppSellerDB` apontando ao WppSeller (DDL aplicado); canal Central ou Twilio sandbox.
- [ ] **Step 2: Cadastro novo** — mandar mensagem com um CPF não cadastrado → nome → e-mail → CEP (testar um válido, um inexistente `00000000`) → `123, sala 2` → foto. Conferir: `tb_cliente` com `CLI_STATUS_APROVACAO='pendente'` e endereço; mensagem "em análise"; mandar "oi" duas vezes → só 1 resposta.
- [ ] **Step 3: Recusa** — `curl -H 'X-Integ-Secret: …' -X POST localhost:8080/integracao/admin/cadastros/<id>/recusar -d '{"analista":"teste","motivo":"Endereço não confere"}'` → em até 5 s o bot manda o motivo; responder `1` → refazer CEP/número/foto → `tb_cliente` volta a `pendente` (sem cliente novo).
- [ ] **Step 4: Aprovação** — vincular vendedor no contato do Bling; `POST .../aprovar` → bot manda "aprovado" + menu.
- [ ] **Step 5: Pedido** — `1` → link → abrir no catálogo (ou `curl` POST do pedido) → bot manda resumo → `2` (link de alteração com carrinho) → reenviar → resumo novo → `1` → `tb_pedido.PED_STATUS='Recebido'` → IntegBlind cria no Bling → bot manda "Pedido nº …" (e "Reserva nº …" se faltou saldo).
- [ ] **Step 6: Expiração** — criar pedido e `UPDATE tb_pedido SET PED_EXPIRA_EM = NOW() - INTERVAL 1 MINUTE WHERE PED_CODIGO=…` → próximo ciclo do IntegBlind → bot avisa expiração e conversa volta ao menu.
- [ ] **Step 7: Deploy** — envs `IntegBlind__Url`, `IntegBlind__Secret` no Render/Railway; 1 réplica (ver comentário do `EventoBotRepository`).
- [ ] **Step 8: Commit** de ajustes do teste manual, se houver.
