namespace API_WHATSAPP_SELLER.Models
{
    public class Cliente
    {
        public int CLI_CODIGO { get; set; }
        public string CLI_NOME { get; set; }
        public string CLI_EMAIL { get; set; } = string.Empty;
        public string CLI_TELEFONE { get; set; } = string.Empty;
        public string CLI_CPFCNPJ { get; set; } = string.Empty;
        public DateTime CLI_CREATED_AT { get; set; } = DateTime.Now;
        public DateTime CLI_LAST_UPDATED_AT { get; set;} = DateTime.Now;
        public string? CLI_CEP { get; set; }
        public string? CLI_LOGRADOURO { get; set; }
        public string? CLI_NUMERO { get; set; }
        public string? CLI_COMPLEMENTO { get; set; }
        public string? CLI_BAIRRO { get; set; }
        public string? CLI_CIDADE { get; set; }
        public string? CLI_UF { get; set; }
        public string CLI_STATUS_APROVACAO { get; set; } = StatusAprovacao.Pendente;
        public string? CLI_MOTIVO_RECUSA { get; set; }
    }

    public static class StatusAprovacao
    {
        public const string Pendente = "pendente";
        public const string Aprovado = "aprovado";
        public const string Recusado = "recusado";
    }
}
