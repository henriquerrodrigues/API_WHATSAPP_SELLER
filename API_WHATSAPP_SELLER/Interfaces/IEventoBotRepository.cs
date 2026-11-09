using API_WHATSAPP_SELLER.Models;

namespace API_WHATSAPP_SELLER.Interfaces
{
    public interface IEventoBotRepository
    {
        Task<List<EventoBot>> PendentesAsync(int limite);
        Task MarcarProcessadoAsync(long id);
        // Incrementa tentativas; com maxTentativas atingido vira 'falha'.
        Task MarcarErroAsync(long id, string erro, int maxTentativas);
    }
}
