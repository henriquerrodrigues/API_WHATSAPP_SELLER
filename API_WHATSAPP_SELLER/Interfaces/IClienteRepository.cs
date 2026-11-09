using API_WHATSAPP_SELLER.Models;

namespace API_WHATSAPP_SELLER.Interfaces
{
    public interface IClienteRepository
    {
        Task<int> CreateClienteAsync(Cliente newCliente);
        Task<int> CreateClienteComFotoAsync(Cliente newCliente, FotoCliente foto);
        Task<bool> RefazerCadastroAsync(Cliente cliente, FotoCliente foto);
        Task<List<Cliente>> GetClientesAsync();
        Task<Cliente> BuscarPorCpf(string cpf);
        Task<Cliente?> GetByTelefoneAsync(string telefone);
        Task<Cliente?> GetByCodigoAsync(int codigo);
    }
}
