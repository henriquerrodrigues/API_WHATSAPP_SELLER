using API_WHATSAPP_SELLER.Models;

namespace API_WHATSAPP_SELLER.Interfaces
{
    public interface IPedidoCatalogoRepository
    {
        // true = estava AguardandoConfirmacao e mudou; false = expirou/cancelado/já confirmado.
        Task<bool> ConfirmarAsync(int pedidoId, int clienteId);
        Task<bool> CancelarAsync(int pedidoId, int clienteId);
        Task<List<PedidoResumo>> UltimosAsync(int clienteId, int quantidade);
    }
}
