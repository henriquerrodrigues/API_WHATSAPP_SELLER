using System.Net.Http.Json;
using System.Text.Json;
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
                if (r == null || r.TeveErro)
                    return new ResultadoCep(SituacaoCep.NaoEncontrado, null);
                return new ResultadoCep(SituacaoCep.Encontrado, new EnderecoParcial
                {
                    Cep = cep, Logradouro = r.Logradouro ?? "", Bairro = r.Bairro ?? "",
                    Cidade = r.Localidade ?? "", Uf = r.Uf ?? ""
                });
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
            {
                return new ResultadoCep(SituacaoCep.Indisponivel, null);
            }
        }

        private sealed class RespostaViaCep
        {
            // A ViaCEP devolve "erro": true ou "erro": "true"; qualquer valor presente que não seja false conta como erro.
            [JsonPropertyName("erro")] public JsonElement? Erro { get; set; }
            [JsonPropertyName("logradouro")] public string? Logradouro { get; set; }
            [JsonPropertyName("bairro")] public string? Bairro { get; set; }
            [JsonPropertyName("localidade")] public string? Localidade { get; set; }
            [JsonPropertyName("uf")] public string? Uf { get; set; }

            public bool TeveErro => Erro is { } e
                && e.ValueKind != JsonValueKind.Null
                && e.ValueKind != JsonValueKind.False
                && !(e.ValueKind == JsonValueKind.String && string.Equals(e.GetString(), "false", StringComparison.OrdinalIgnoreCase));
        }
    }
}
