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

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        public void StatusSemNumeroBlingUsaNumeroInterno(string? numeroBling)
        {
            MensagensBot.StatusPedidoBling(new PayloadStatus(42, "normal", numeroBling!, "Rejeitado"))
                .Should().Be("📦 Pedido *nº 42*: Rejeitado");
            MensagensBot.StatusPedidoBling(new PayloadStatus(43, "reserva", numeroBling!, "Rejeitado"))
                .Should().Be("📦 Reserva *nº 43*: Rejeitado");
        }
    }
}
