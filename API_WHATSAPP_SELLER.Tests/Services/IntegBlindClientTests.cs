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
            h.Corpos.Single().Should().Be("{\"cliente\":7,\"pedidoAlterar\":42}");
        }

        [Fact]
        public async Task GerarLink_409ViraSemAcesso()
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
