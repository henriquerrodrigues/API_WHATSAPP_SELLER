using API_WHATSAPP_SELLER.Interfaces;
using API_WHATSAPP_SELLER.Models;
using Dapper;
using MySqlConnector;

namespace API_WHATSAPP_SELLER.Repository
{
    // Uma instância do seller por vez consome o outbox (deploy com 1 réplica).
    // Com mais réplicas, trocar PendentesAsync por reserva com FOR UPDATE SKIP LOCKED.
    public class EventoBotRepository : IEventoBotRepository
    {
        private readonly IConfiguration _configuration;

        public EventoBotRepository(IConfiguration configuration) => _configuration = configuration;

        private MySqlConnection Connection() => new(_configuration.GetConnectionString("WppSellerDB"));

        public async Task<List<EventoBot>> PendentesAsync(int limite)
        {
            const string sql = @"
                SELECT IBEB_Codigo, IBEB_Tipo, IBEB_Cli_Codigo, CAST(IBEB_Payload AS CHAR) AS IBEB_Payload, IBEB_Tentativas
                FROM tb_Integ_Bling_Evento_Bot
                WHERE IBEB_Status = 'pendente'
                ORDER BY IBEB_Codigo
                LIMIT @limite";
            await using var conn = Connection();
            return (await conn.QueryAsync<EventoBot>(sql, new { limite })).ToList();
        }

        public async Task MarcarProcessadoAsync(long id)
        {
            const string sql = @"UPDATE tb_Integ_Bling_Evento_Bot
                SET IBEB_Status = 'processado', IBEB_Processado_Em = NOW() WHERE IBEB_Codigo = @id";
            await using var conn = Connection();
            await conn.ExecuteAsync(sql, new { id });
        }

        public async Task MarcarErroAsync(long id, string erro, int maxTentativas)
        {
            const string sql = @"UPDATE tb_Integ_Bling_Evento_Bot
                SET IBEB_Tentativas = IBEB_Tentativas + 1,
                    IBEB_Ultimo_Erro = @erro,
                    IBEB_Status = IF(IBEB_Tentativas >= @maxTentativas, 'falha', 'pendente')
                WHERE IBEB_Codigo = @id";
            await using var conn = Connection();
            await conn.ExecuteAsync(sql, new { id, erro, maxTentativas });
        }
    }
}
