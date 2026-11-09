using System.Text.Json;
using System.Text.Json.Serialization;

namespace API_WHATSAPP_SELLER.Models
{
    // Linha de tb_Integ_Bling_Evento_Bot (gravada pelo IntegBlind).
    public class EventoBot
    {
        public long IBEB_Codigo { get; set; }
        public string IBEB_Tipo { get; set; } = string.Empty;
        public int IBEB_Cli_Codigo { get; set; }
        public string IBEB_Payload { get; set; } = "{}";
        public int IBEB_Tentativas { get; set; }

        private static readonly JsonSerializerOptions Opcoes = new() { PropertyNameCaseInsensitive = true };

        public T Payload<T>() => JsonSerializer.Deserialize<T>(IBEB_Payload, Opcoes)
            ?? throw new InvalidOperationException($"payload vazio no evento {IBEB_Codigo}");
    }

    public static class TipoEventoBot
    {
        public const string CadastroAprovado = "cadastro_aprovado";
        public const string CadastroRecusado = "cadastro_recusado";
        public const string PedidoAguardandoConfirmacao = "pedido_aguardando_confirmacao";
        public const string PedidoStatus = "pedido_status";
        public const string ReservaDisponivel = "reserva_disponivel";
        public const string PedidoExpirado = "pedido_expirado";
    }

    public record PayloadAprovado(string Distribuidora);
    public record PayloadRecusado(string Motivo);
    public record ItemConfirmacao(string Nome, decimal Quantidade, decimal Preco, decimal Disponivel, decimal Reserva);
    public record PayloadConfirmacao(int Pedido, decimal Total, List<ItemConfirmacao> Itens);
    public record PayloadStatus(int Pedido, string Tipo, string NumeroBling, string Situacao);
    public record ItemReserva(string Nome, decimal Quantidade);
    public record PayloadReserva(int Pedido, string NumeroBling, List<ItemReserva> Itens);
    public record PayloadExpirado(int Pedido);
}
