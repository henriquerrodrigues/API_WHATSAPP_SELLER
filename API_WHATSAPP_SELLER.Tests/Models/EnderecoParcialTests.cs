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
