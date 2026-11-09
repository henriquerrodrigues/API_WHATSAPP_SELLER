using API_WHATSAPP_SELLER.Interfaces;
using API_WHATSAPP_SELLER.Models;
using API_WHATSAPP_SELLER.Services;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;

namespace API_WHATSAPP_SELLER.Tests.Services
{
    public class EventoBotWorkerTests
    {
        [Fact]
        public async Task Ciclo_ProcessaEMarcaOuRegistraErro()
        {
            var repo = new Mock<IEventoBotRepository>();
            repo.Setup(r => r.PendentesAsync(50)).ReturnsAsync(new List<EventoBot>
            {
                new() { IBEB_Codigo = 1, IBEB_Tipo = TipoEventoBot.PedidoStatus, IBEB_Cli_Codigo = 9 },
                new() { IBEB_Codigo = 2, IBEB_Tipo = "xyz", IBEB_Cli_Codigo = 9 }
            });
            var processados = new List<long>();
            Task Processar(EventoBot ev)
            {
                if (ev.IBEB_Tipo == "xyz") throw new InvalidOperationException("tipo desconhecido");
                processados.Add(ev.IBEB_Codigo);
                return Task.CompletedTask;
            }

            await EventoBotWorker.RodarCicloAsync(repo.Object, Processar, NullLogger.Instance);

            processados.Should().Equal(1);
            repo.Verify(r => r.MarcarProcessadoAsync(1), Times.Once);
            repo.Verify(r => r.MarcarErroAsync(2, "tipo desconhecido", EventoBotWorker.MaxTentativas), Times.Once);
        }

        [Fact]
        public async Task Ciclo_FalhaDeUmClienteNaoProcessaEventosSeguintesDele()
        {
            var repo = new Mock<IEventoBotRepository>();
            repo.Setup(r => r.PendentesAsync(50)).ReturnsAsync(new List<EventoBot>
            {
                new() { IBEB_Codigo = 1, IBEB_Tipo = "a", IBEB_Cli_Codigo = 9 },
                new() { IBEB_Codigo = 2, IBEB_Tipo = "b", IBEB_Cli_Codigo = 9 },
                new() { IBEB_Codigo = 3, IBEB_Tipo = "c", IBEB_Cli_Codigo = 10 }
            });
            var processados = new List<long>();
            Task Processar(EventoBot ev)
            {
                if (ev.IBEB_Codigo == 1) throw new InvalidOperationException("falhou");
                processados.Add(ev.IBEB_Codigo);
                return Task.CompletedTask;
            }

            await EventoBotWorker.RodarCicloAsync(repo.Object, Processar, NullLogger.Instance);

            processados.Should().Equal(3);
            repo.Verify(r => r.MarcarErroAsync(1, "falhou", EventoBotWorker.MaxTentativas), Times.Once);
            repo.Verify(r => r.MarcarProcessadoAsync(2), Times.Never);
            repo.Verify(r => r.MarcarErroAsync(2, It.IsAny<string>(), It.IsAny<int>()), Times.Never);
            repo.Verify(r => r.MarcarProcessadoAsync(3), Times.Once);
        }
    }
}
