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
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
            {
                return new LinkCatalogo(SituacaoLink.Falha, null);
            }
        }

        private sealed record RespostaLink(string Url);
    }
}
