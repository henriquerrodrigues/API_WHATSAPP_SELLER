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
            _conversas.Setup(c => c.BuscaPorTelefone(It.IsAny<string>())).ReturnsAsync((Conversa?)null);
            _conversas.Setup(c => c.BuscaPorCliente(9)).ReturnsAsync((Conversa?)null);
            _clientes.Setup(c => c.GetByCodigoAsync(9)).ReturnsAsync(new Cliente { CLI_CODIGO = 9, CLI_TELEFONE = "55999990000" });

            await _sut.ProcessarAsync(Evento(TipoEventoBot.PedidoStatus, "{\"pedido\":42,\"tipo\":\"normal\",\"numeroBling\":\"1\",\"situacao\":\"X\"}"));

            _conversas.Verify(c => c.Criar(It.Is<Conversa>(x => x.CON_TELEFONE == "whatsapp:+5555999990000" && x.CON_CLICODIGO == 9)), Times.Once);
            _envio.Verify(e => e.EnviarMensagem("whatsapp:+5555999990000", It.IsAny<string>()), Times.Once);
        }

        [Fact]
        public async Task SemConversaPorCliente_ReusaConversaPorTelefone()
        {
            var existente = new Conversa { CON_CODIGO = 7, CON_TELEFONE = "whatsapp:+5555999990000", CON_ETAPA = EtapaConversa.MenuCliente };
            _conversas.Setup(c => c.BuscaPorCliente(9)).ReturnsAsync((Conversa?)null);
            _conversas.Setup(c => c.BuscaPorTelefone("whatsapp:+5555999990000")).ReturnsAsync(existente);
            _clientes.Setup(c => c.GetByCodigoAsync(9)).ReturnsAsync(new Cliente { CLI_CODIGO = 9, CLI_TELEFONE = "(55) 99999-0000" });

            await _sut.ProcessarAsync(Evento(TipoEventoBot.PedidoStatus, "{\"pedido\":42,\"tipo\":\"normal\",\"numeroBling\":\"1\",\"situacao\":\"X\"}"));

            existente.CON_CLICODIGO.Should().Be(9);
            _conversas.Verify(c => c.Atualizar(existente), Times.Once);
            _conversas.Verify(c => c.Criar(It.IsAny<Conversa>()), Times.Never);
            _envio.Verify(e => e.EnviarMensagem("whatsapp:+5555999990000", It.IsAny<string>()), Times.Once);
        }

        [Fact]
        public async Task TelefoneVazio_Lanca()
        {
            _conversas.Setup(c => c.BuscaPorCliente(9)).ReturnsAsync((Conversa?)null);
            _clientes.Setup(c => c.GetByCodigoAsync(9)).ReturnsAsync(new Cliente { CLI_CODIGO = 9, CLI_TELEFONE = "" });
            await FluentActions.Invoking(() => _sut.ProcessarAsync(Evento(TipoEventoBot.PedidoStatus, "{}"))).Should().ThrowAsync<InvalidOperationException>();
        }

        [Fact]
        public async Task AprovadoRefazendo_VaiParaMenu()
        {
            _conversa.CON_ETAPA = EtapaConversa.AguardandoCep;
            _conversa.CON_ULTIMA_MENSAGEM = new EnderecoParcial { Refazendo = true }.ParaJson();
            await _sut.ProcessarAsync(Evento(TipoEventoBot.CadastroAprovado, "{\"distribuidora\":\"X\"}"));
            _conversa.CON_ETAPA.Should().Be(EtapaConversa.MenuCliente);
            _conversa.CON_ULTIMA_MENSAGEM.Should().BeNull();
        }

        [Fact]
        public async Task AprovadoForaDaAnalise_MantemEtapaEEnvia()
        {
            _conversa.CON_ETAPA = EtapaConversa.AguardandoConfirmacaoPedido;
            await _sut.ProcessarAsync(Evento(TipoEventoBot.CadastroAprovado, "{\"distribuidora\":\"X\"}"));
            _conversa.CON_ETAPA.Should().Be(EtapaConversa.AguardandoConfirmacaoPedido);
            _conversas.Verify(c => c.Atualizar(It.IsAny<Conversa>()), Times.Never);
            _envio.Verify(e => e.EnviarMensagem(_conversa.CON_TELEFONE, MensagensBot.CadastroAprovado("X")), Times.Once);
        }

        [Fact]
        public async Task ConfirmacaoRepetida_NaoCancelaMesmoPedido()
        {
            _conversa.CON_PEDCODIGO = 42;
            await _sut.ProcessarAsync(Evento(TipoEventoBot.PedidoAguardandoConfirmacao, "{\"pedido\":42,\"total\":1,\"itens\":[]}"));
            _pedidos.Verify(p => p.CancelarAsync(It.IsAny<int>(), It.IsAny<int>()), Times.Never);
        }

        [Fact]
        public async Task TipoDesconhecidoLanca()
        {
            await FluentActions.Invoking(() => _sut.ProcessarAsync(Evento("xyz", "{}"))).Should().ThrowAsync<InvalidOperationException>();
        }
    }
}
