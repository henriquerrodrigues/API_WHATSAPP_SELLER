using API_WHATSAPP_SELLER.Interfaces;
using API_WHATSAPP_SELLER.Models;
using Microsoft.Extensions.Options;

namespace API_WHATSAPP_SELLER.Services
{
    public class EventoBotWorker : BackgroundService
    {
        public const int MaxTentativas = 5;
        private const int Lote = 50;

        private readonly IServiceScopeFactory _scopes;
        private readonly ILogger<EventoBotWorker> _logger;
        private readonly TimeSpan _intervalo;

        public EventoBotWorker(IServiceScopeFactory scopes, IOptions<EventoBotSettings> options, ILogger<EventoBotWorker> logger)
        {
            _scopes = scopes;
            _logger = logger;
            _intervalo = TimeSpan.FromSeconds(Math.Max(1, options.Value.IntervaloSegundos));
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    using var scope = _scopes.CreateScope();
                    var repo = scope.ServiceProvider.GetRequiredService<IEventoBotRepository>();
                    var processor = scope.ServiceProvider.GetRequiredService<EventoBotProcessor>();
                    await RodarCicloAsync(repo, processor.ProcessarAsync, _logger);
                }
                catch (Exception ex)
                {
                    // Banco fora etc.: tenta de novo no próximo intervalo.
                    _logger.LogError(ex, "Ciclo do outbox de eventos falhou");
                }
                await Task.Delay(_intervalo, stoppingToken);
            }
        }

        public static async Task RodarCicloAsync(IEventoBotRepository repo, Func<EventoBot, Task> processar, ILogger logger)
        {
            // Falhou: eventos seguintes do mesmo cliente esperam (ordem por cliente).
            var bloqueados = new HashSet<int>();
            foreach (var ev in await repo.PendentesAsync(Lote))
            {
                if (bloqueados.Contains(ev.IBEB_Cli_Codigo))
                    continue;
                try
                {
                    await processar(ev);
                    await repo.MarcarProcessadoAsync(ev.IBEB_Codigo);
                }
                catch (Exception ex)
                {
                    bloqueados.Add(ev.IBEB_Cli_Codigo);
                    logger.LogError(ex, "Evento {Id} ({Tipo}) falhou", ev.IBEB_Codigo, ev.IBEB_Tipo);
                    await repo.MarcarErroAsync(ev.IBEB_Codigo, ex.Message, MaxTentativas);
                }
            }
        }
    }
}
