using API_WHATSAPP_SELLER.Interfaces;
using API_WHATSAPP_SELLER.Models;
using API_WHATSAPP_SELLER.Models.Enum;

namespace API_WHATSAPP_SELLER.Services
{
    // Aplica um evento do outbox: muda a etapa da conversa (quando o evento
    // pede) e envia a mensagem. Grava a conversa ANTES de enviar: se o envio
    // falhar, o evento volta para retry e o reenvio é idempotente.
    public class EventoBotProcessor
    {
        private readonly IConversaRepository _conversas;
        private readonly IClienteRepository _clientes;
        private readonly IPedidoCatalogoRepository _pedidos;
        private readonly IEnvioMensagemService _envio;
        private readonly ILogger<EventoBotProcessor> _logger;

        public EventoBotProcessor(IConversaRepository conversas, IClienteRepository clientes, IPedidoCatalogoRepository pedidos,
            IEnvioMensagemService envio, ILogger<EventoBotProcessor> logger)
        {
            _conversas = conversas;
            _clientes = clientes;
            _pedidos = pedidos;
            _envio = envio;
            _logger = logger;
        }

        public async Task ProcessarAsync(EventoBot ev)
        {
            var conversa = await ConversaDoCliente(ev.IBEB_Cli_Codigo);
            string mensagem;
            switch (ev.IBEB_Tipo)
            {
                case TipoEventoBot.CadastroAprovado:
                    var aprovado = ev.Payload<PayloadAprovado>();
                    if (conversa.CON_ETAPA == EtapaConversa.AguardandoAprovacao || EnderecoParcial.De(conversa.CON_ULTIMA_MENSAGEM).Refazendo)
                    {
                        conversa.CON_ETAPA = EtapaConversa.MenuCliente;
                        conversa.CON_ULTIMA_MENSAGEM = null;
                        await _conversas.Atualizar(conversa);
                    }
                    mensagem = MensagensBot.CadastroAprovado(aprovado.Distribuidora);
                    break;

                case TipoEventoBot.CadastroRecusado:
                    var recusado = ev.Payload<PayloadRecusado>();
                    conversa.CON_ETAPA = EtapaConversa.AguardandoAprovacao;
                    conversa.CON_ULTIMA_MENSAGEM = BotService.MarcaRecusado;
                    await _conversas.Atualizar(conversa);
                    mensagem = MensagensBot.CadastroRecusado(recusado.Motivo);
                    break;

                case TipoEventoBot.PedidoAguardandoConfirmacao:
                    var confirmacao = ev.Payload<PayloadConfirmacao>();
                    if (conversa.CON_PEDCODIGO is { } anterior && anterior != confirmacao.Pedido)
                        await _pedidos.CancelarAsync(anterior, ev.IBEB_Cli_Codigo);
                    conversa.CON_ETAPA = EtapaConversa.AguardandoConfirmacaoPedido;
                    conversa.CON_PEDCODIGO = confirmacao.Pedido;
                    await _conversas.Atualizar(conversa);
                    mensagem = MensagensBot.ResumoPedido(confirmacao);
                    break;

                case TipoEventoBot.PedidoStatus:
                    mensagem = MensagensBot.StatusPedidoBling(ev.Payload<PayloadStatus>());
                    break;

                case TipoEventoBot.ReservaDisponivel:
                    mensagem = MensagensBot.ReservaDisponivel(ev.Payload<PayloadReserva>());
                    break;

                case TipoEventoBot.PedidoExpirado:
                    var expirado = ev.Payload<PayloadExpirado>();
                    if (conversa.CON_PEDCODIGO == expirado.Pedido)
                    {
                        conversa.CON_ETAPA = EtapaConversa.MenuCliente;
                        conversa.CON_PEDCODIGO = null;
                        await _conversas.Atualizar(conversa);
                    }
                    mensagem = MensagensBot.PedidoExpirado(expirado.Pedido);
                    break;

                default:
                    throw new InvalidOperationException($"tipo de evento desconhecido: {ev.IBEB_Tipo}");
            }
            // Conversa Finalizada (ticket fechado) recebe a mensagem e continua Finalizada.
            await _envio.EnviarMensagem(conversa.CON_TELEFONE, mensagem);
        }

        private async Task<Conversa> ConversaDoCliente(int clienteId)
        {
            var conversa = await _conversas.BuscaPorCliente(clienteId);
            if (conversa != null)
                return conversa;

            var cliente = await _clientes.GetByCodigoAsync(clienteId)
                ?? throw new InvalidOperationException($"cliente {clienteId} não existe");
            var digitos = new string((cliente.CLI_TELEFONE ?? "").Where(char.IsDigit).ToArray());
            if ((digitos.Length == 12 || digitos.Length == 13) && digitos.StartsWith("55"))
                digitos = digitos[2..];
            if (digitos.Length == 0)
                throw new InvalidOperationException($"cliente {clienteId} sem telefone");
            var telefone = $"whatsapp:+55{digitos}";

            var porTelefone = await _conversas.BuscaPorTelefone(telefone);
            if (porTelefone != null)
            {
                porTelefone.CON_CLICODIGO = clienteId;
                await _conversas.Atualizar(porTelefone);
                return porTelefone;
            }

            conversa = new Conversa
            {
                CON_TELEFONE = telefone,
                CON_CLICODIGO = clienteId,
                CON_ETAPA = EtapaConversa.MenuCliente,
                CON_STATUS = StatusConversa.Finalizada
            };
            await _conversas.Criar(conversa);
            return await _conversas.BuscaPorCliente(clienteId) ?? conversa;
        }
    }
}
