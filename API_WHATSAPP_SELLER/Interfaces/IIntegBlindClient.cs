namespace API_WHATSAPP_SELLER.Interfaces
{
    public enum SituacaoLink { Ok, ClienteSemAcesso, Falha }

    public record LinkCatalogo(SituacaoLink Situacao, string? Url);

    public interface IIntegBlindClient
    {
        Task<LinkCatalogo> GerarLinkCatalogoAsync(int clienteId, int? pedidoAlterar);
    }
}
