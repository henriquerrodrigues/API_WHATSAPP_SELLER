using System.Net;
using System.Text;
using API_WHATSAPP_SELLER.Interfaces;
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
            r.Endereco.Cep.Should().Be("98801000");
            h.Requisicoes.Single().RequestUri!.ToString().Should().Be("https://viacep.com.br/ws/98801000/json/");
        }

        [Theory]
        [InlineData("{\"erro\":true}")]
        [InlineData("{\"erro\":\"true\"}")]
        public async Task CepInexistente(string corpo)
        {
            var r = await Sut(new FakeHandler(_ => Json(corpo))).ConsultarAsync("00000000");
            r.Situacao.Should().Be(SituacaoCep.NaoEncontrado);
        }

        [Fact]
        public async Task ErroFalsoNaoEhErro()
        {
            var r = await Sut(new FakeHandler(_ => Json("{\"erro\":false,\"logradouro\":\"Rua A\"}"))).ConsultarAsync("98801000");
            r.Situacao.Should().Be(SituacaoCep.Encontrado);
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
