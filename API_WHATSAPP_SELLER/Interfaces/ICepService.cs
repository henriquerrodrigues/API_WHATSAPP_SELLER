using API_WHATSAPP_SELLER.Models;

namespace API_WHATSAPP_SELLER.Interfaces
{
    public enum SituacaoCep { Encontrado, NaoEncontrado, Indisponivel }

    public record ResultadoCep(SituacaoCep Situacao, EnderecoParcial? Endereco);

    public interface ICepService
    {
        Task<ResultadoCep> ConsultarAsync(string cep);
    }
}
