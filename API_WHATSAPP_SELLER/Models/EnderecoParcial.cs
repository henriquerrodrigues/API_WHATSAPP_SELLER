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
        public string Numero { get; set; } = string.Empty;
        public string Complemento { get; set; } = string.Empty;
        public bool Refazendo { get; set; }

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
