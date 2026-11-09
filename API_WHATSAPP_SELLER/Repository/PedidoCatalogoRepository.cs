using API_WHATSAPP_SELLER.Interfaces;
using API_WHATSAPP_SELLER.Models;
using Dapper;
using MySqlConnector;

namespace API_WHATSAPP_SELLER.Repository
{
    public class PedidoCatalogoRepository : IPedidoCatalogoRepository
    {
        private readonly IConfiguration _configuration;

        public PedidoCatalogoRepository(IConfiguration configuration) => _configuration = configuration;

        private MySqlConnection Connection() => new(_configuration.GetConnectionString("WppSellerDB"));

        // 'Recebido' é o gatilho do ciclo de pedido do IntegBlind.
        public async Task<bool> ConfirmarAsync(int pedidoId, int clienteId) =>
            await MudarStatus(pedidoId, clienteId, "Recebido");

        public async Task<bool> CancelarAsync(int pedidoId, int clienteId) =>
            await MudarStatus(pedidoId, clienteId, "Cancelado");

        private async Task<bool> MudarStatus(int pedidoId, int clienteId, string status)
        {
            const string sql = @"
                UPDATE tb_pedido SET PED_STATUS = @status, PED_ATUALIZADO_EM = NOW()
                WHERE PED_CODIGO = @pedidoId AND PED_CLICODIGO = @clienteId AND PED_STATUS = 'AguardandoConfirmacao'";
            await using var conn = Connection();
            return await conn.ExecuteAsync(sql, new { status, pedidoId, clienteId }) == 1;
        }

        public async Task<List<PedidoResumo>> UltimosAsync(int clienteId, int quantidade)
        {
            const string sql = @"
                SELECT PED_CODIGO, PED_DATA_PEDIDO, PED_STATUS, PED_BLING_SITUACAO, PED_TIPO
                FROM tb_pedido
                WHERE PED_CLICODIGO = @clienteId AND PED_STATUS NOT IN ('Cancelado', 'Expirado', 'AguardandoConfirmacao')
                ORDER BY PED_CODIGO DESC
                LIMIT @quantidade";
            await using var conn = Connection();
            return (await conn.QueryAsync<PedidoResumo>(sql, new { clienteId, quantidade })).ToList();
        }
    }
}
