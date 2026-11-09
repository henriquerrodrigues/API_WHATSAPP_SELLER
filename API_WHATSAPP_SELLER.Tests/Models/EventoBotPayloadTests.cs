using API_WHATSAPP_SELLER.Models;
using FluentAssertions;
using Xunit;

namespace API_WHATSAPP_SELLER.Tests.Models
{
    // Amostras exatas do JSON (camelCase) gravado pelo IntegBlind no outbox.
    public class EventoBotPayloadTests
    {
        private static EventoBot Ev(string json) => new() { IBEB_Codigo = 1, IBEB_Payload = json };

        [Fact]
        public void Aprovado() =>
            Ev("{\"distribuidora\":\"Santo Ângelo\"}").Payload<PayloadAprovado>().Distribuidora.Should().Be("Santo Ângelo");

        [Fact]
        public void Recusado() =>
            Ev("{\"motivo\":\"CNPJ baixado\"}").Payload<PayloadRecusado>().Motivo.Should().Be("CNPJ baixado");

        [Fact]
        public void Confirmacao()
        {
            var p = Ev("{\"itens\":[{\"nome\":\"Sorvete\",\"quantidade\":10,\"preco\":35.94,\"disponivel\":6,\"reserva\":4}],\"pedido\":42,\"total\":359.4}")
                .Payload<PayloadConfirmacao>();
            p.Pedido.Should().Be(42);
            p.Total.Should().Be(359.4m);
            var i = p.Itens.Should().ContainSingle().Subject;
            i.Nome.Should().Be("Sorvete");
            i.Quantidade.Should().Be(10);
            i.Preco.Should().Be(35.94m);
            i.Disponivel.Should().Be(6);
            i.Reserva.Should().Be(4);
        }

        [Fact]
        public void Status()
        {
            var p = Ev("{\"numeroBling\":\"1234\",\"pedido\":42,\"situacao\":\"Em aberto\",\"tipo\":\"normal\"}").Payload<PayloadStatus>();
            p.NumeroBling.Should().Be("1234");
            p.Pedido.Should().Be(42);
            p.Situacao.Should().Be("Em aberto");
            p.Tipo.Should().Be("normal");
        }

        [Fact]
        public void Reserva()
        {
            var p = Ev("{\"itens\":[{\"nome\":\"S\",\"quantidade\":4}],\"numeroBling\":\"100\",\"pedido\":10}").Payload<PayloadReserva>();
            p.NumeroBling.Should().Be("100");
            p.Pedido.Should().Be(10);
            p.Itens.Should().ContainSingle().Which.Should().Be(new ItemReserva("S", 4));
        }

        [Fact]
        public void Expirado() =>
            Ev("{\"pedido\":42}").Payload<PayloadExpirado>().Pedido.Should().Be(42);
    }
}
