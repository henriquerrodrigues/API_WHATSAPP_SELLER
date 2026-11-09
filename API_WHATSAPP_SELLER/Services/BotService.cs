using API_WHATSAPP_SELLER.Exceptions;
using API_WHATSAPP_SELLER.Interfaces;
using API_WHATSAPP_SELLER.Models;
using API_WHATSAPP_SELLER.Models.Enum;
using Microsoft.Extensions.Caching.Memory;
using System.Linq;

namespace API_WHATSAPP_SELLER.Services
{
    public class BotService : IBotService
    {
        private static readonly HashSet<string> TiposFotoAceitos = new(StringComparer.OrdinalIgnoreCase)
        {
            "image/jpeg",
            "image/png",
            "image/webp"
        };

        private readonly IEnvioMensagemService _envioService;
        private readonly IConversaRepository _conversaRepository;
        private readonly IClienteService _clienteService;
        private readonly IClienteRepository _clienteRepository;
        private readonly IMidiaService _midiaService;
        private readonly ICepService _cep;
        private readonly IIntegBlindClient _integBlind;
        private readonly IPedidoCatalogoRepository _pedidosCatalogo;
        private readonly IMemoryCache _cache;
        private readonly ILogger<BotService> _logger;

        public const string MarcaRecusado = "recusado";
        public const string MarcaRefazendo = "{\"Refazendo\":true}";
        private static readonly TimeSpan JanelaAvisoAnalise = TimeSpan.FromMinutes(30);

        public BotService(
            IEnvioMensagemService envioService,
            IConversaRepository conversaRepository,
            IClienteService clienteService,
            IClienteRepository clienteRepository,
            IMidiaService midiaService,
            ICepService cepService,
            IIntegBlindClient integBlind,
            IPedidoCatalogoRepository pedidosCatalogo,
            IMemoryCache cache,
            ILogger<BotService> logger)
        {
            _envioService = envioService;
            _conversaRepository = conversaRepository;
            _clienteService = clienteService;
            _clienteRepository = clienteRepository;
            _midiaService = midiaService;
            _cep = cepService;
            _integBlind = integBlind;
            _pedidosCatalogo = pedidosCatalogo;
            _cache = cache;
            _logger = logger;
        }

        // Falha de envio não interrompe o fluxo: a conversa já foi gravada e o
        // webhook precisa responder 200 para a central não repetir o repasse.
        private async Task Responder(string telefone, string mensagem)
        {
            try
            {
                await _envioService.EnviarMensagem(telefone, mensagem);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Falha ao enviar mensagem para {Telefone}", telefone);
            }
        }

        public async Task ProcessarMensagem(MensagemRecebida mensagem)
        {
            var conversa = await _conversaRepository.BuscaPorTelefone(mensagem.Telefone);

            if (conversa == null)
            {
                await IniciarConversa(mensagem.Telefone);
                return;
            }

            if (conversa.CON_STATUS != StatusConversa.Ativa)
            {
                await ReabrirConversa(conversa);
                return;
            }

            var texto = mensagem.Texto;

            switch (conversa.CON_ETAPA)
            {
                case EtapaConversa.AguardandoCpf:
                    await ProcessarCpf(conversa, texto);
                    break;

                case EtapaConversa.AguardandoNome:
                    await ProcessarNome(conversa, texto);
                    break;

                case EtapaConversa.AguardandoEmail:
                    await ProcessarEmail(conversa, texto);
                    break;

                case EtapaConversa.AguardandoCep:
                    await ProcessarCep(conversa, texto);
                    break;

                case EtapaConversa.AguardandoNumero:
                    await ProcessarNumero(conversa, texto);
                    break;

                case EtapaConversa.AguardandoFotoFachada:
                    await ProcessarFotoFachada(conversa, mensagem.Midia);
                    break;

                case EtapaConversa.AguardandoAprovacao:
                    await ProcessarEmAnalise(conversa, texto);
                    break;

                case EtapaConversa.AguardandoConfirmacaoPedido:
                    await ProcessarConfirmacao(conversa, texto);
                    break;

                default:
                    // MenuCliente e etapas antigas (NovoPedido, AcompanhandoPedido) caem no menu.
                    await ProcessarMenu(conversa, texto);
                    break;
            }
        }

        // Ticket fechado na central. Só muda o status; a próxima mensagem do
        // cliente reabre a conversa (ver ReabrirConversa).
        public async Task EncerrarConversa(string telefone)
        {
            var conversa = await _conversaRepository.BuscaPorTelefone(telefone);
            if (conversa == null || conversa.CON_STATUS == StatusConversa.Finalizada)
                return;

            conversa.CON_STATUS = StatusConversa.Finalizada;
            await _conversaRepository.Atualizar(conversa);
        }

        private async Task IniciarConversa(string telefone)
        {
            var conversa = new Conversa
            {
                CON_TELEFONE = telefone,
                CON_ETAPA = EtapaConversa.AguardandoCpf
            };

            await _conversaRepository.Criar(conversa);

            await Responder(telefone, MensagensBot.BoasVindas());
        }

        // Ticket fechado na central (reset): a primeira mensagem depois só reabre
        // a conversa e o conteúdo dela é ignorado.
        private async Task ReabrirConversa(Conversa conversa)
        {
            conversa.CON_STATUS = StatusConversa.Ativa;

            if (conversa.CON_ETAPA is EtapaConversa.AguardandoAprovacao or EtapaConversa.AguardandoConfirmacaoPedido)
            {
                await _conversaRepository.Atualizar(conversa);
                await ProcessarMensagemNaEtapa(conversa, string.Empty); // análise: aviso; confirmação: opções
                return;
            }

            if (conversa.CON_ETAPA is EtapaConversa.AguardandoCep or EtapaConversa.AguardandoNumero or EtapaConversa.AguardandoFotoFachada
                && EnderecoParcial.De(conversa.CON_ULTIMA_MENSAGEM).Refazendo)
            {
                // Cliente recusado refazendo o cadastro: mantém a etapa e repete o pedido do passo.
                await _conversaRepository.Atualizar(conversa);
                var parcial = EnderecoParcial.De(conversa.CON_ULTIMA_MENSAGEM);
                var prompt = conversa.CON_ETAPA switch
                {
                    EtapaConversa.AguardandoCep => MensagensBot.PedirCep,
                    EtapaConversa.AguardandoNumero => !string.IsNullOrEmpty(parcial.Logradouro)
                        ? MensagensBot.PedirNumero(parcial)
                        : string.IsNullOrEmpty(parcial.Cidade)
                            ? MensagensBot.PedirNumeroERua
                            : MensagensBot.PedirRuaENumero(parcial),
                    _ => MensagensBot.PedirFotoFachada
                };
                await Responder(conversa.CON_TELEFONE, prompt);
                return;
            }

            if (conversa.CON_CLICODIGO.HasValue)
            {
                conversa.CON_ETAPA = EtapaConversa.MenuCliente;
                await _conversaRepository.Atualizar(conversa);

                await Responder(conversa.CON_TELEFONE, MensagensBot.BoasVindasDeVolta());
                return;
            }

            conversa.CON_ETAPA = EtapaConversa.AguardandoCpf;
            await _conversaRepository.Atualizar(conversa);

            await Responder(conversa.CON_TELEFONE, MensagensBot.BoasVindas());
        }

        private async Task ProcessarMensagemNaEtapa(Conversa conversa, string texto)
        {
            switch (conversa.CON_ETAPA)
            {
                case EtapaConversa.AguardandoAprovacao:
                    await ProcessarEmAnalise(conversa, texto);
                    break;
                case EtapaConversa.AguardandoConfirmacaoPedido:
                    await Responder(conversa.CON_TELEFONE, MensagensBot.OpcaoConfirmacaoInvalida);
                    break;
            }
        }

        private async Task ProcessarCpf(Conversa conversa, string cpf)
        {
            if (!_clienteService.TryNormalizarCpfCnpj(cpf, out var cpfNormalizado))
            {
                await Responder(conversa.CON_TELEFONE, MensagensBot.CpfInvalido);
                return;
            }

            var cliente = await _clienteService.BuscaPorCpf(cpfNormalizado);

            cliente ??= await _clienteRepository.GetByTelefoneAsync(NormalizarTelefoneCliente(conversa.CON_TELEFONE));

            if (cliente != null)
            {
                conversa.CON_CPF = cliente.CLI_CPFCNPJ;
                conversa.CON_CLICODIGO = cliente.CLI_CODIGO;
                await IrParaEtapaDoStatus(conversa, cliente);
                return;
            }

            conversa.CON_CPF = cpfNormalizado;
            conversa.CON_ETAPA = EtapaConversa.AguardandoNome;

            await _conversaRepository.Atualizar(conversa);

            await Responder(conversa.CON_TELEFONE, MensagensBot.CadastroNaoEncontrado);
        }

        private async Task IrParaEtapaDoStatus(Conversa conversa, Cliente cliente)
        {
            switch (cliente.CLI_STATUS_APROVACAO)
            {
                case StatusAprovacao.Aprovado:
                    conversa.CON_ETAPA = EtapaConversa.MenuCliente;
                    conversa.CON_ULTIMA_MENSAGEM = null;
                    await _conversaRepository.Atualizar(conversa);
                    await Responder(conversa.CON_TELEFONE, MensagensBot.ClienteEncontrado(cliente.CLI_NOME));
                    break;
                case StatusAprovacao.Recusado:
                    conversa.CON_ETAPA = EtapaConversa.AguardandoAprovacao;
                    conversa.CON_ULTIMA_MENSAGEM = MarcaRecusado;
                    await _conversaRepository.Atualizar(conversa);
                    await Responder(conversa.CON_TELEFONE, MensagensBot.CadastroRecusado(cliente.CLI_MOTIVO_RECUSA ?? "não informado"));
                    break;
                default:
                    conversa.CON_ETAPA = EtapaConversa.AguardandoAprovacao;
                    conversa.CON_ULTIMA_MENSAGEM = null;
                    await _conversaRepository.Atualizar(conversa);
                    MarcarAvisoAnalise(conversa.CON_TELEFONE);
                    await Responder(conversa.CON_TELEFONE, MensagensBot.AindaEmAnalise);
                    break;
            }
        }

        private void MarcarAvisoAnalise(string telefone) =>
            _cache.Set($"aviso-analise:{telefone}", true, JanelaAvisoAnalise);

        private async Task ProcessarNome(Conversa conversa, string nome)
        {
            if (!_clienteService.NomeValido(nome))
            {
                await Responder(conversa.CON_TELEFONE, MensagensBot.NomeInvalido);
                return;
            }

            conversa.CON_NOME = nome.Trim();
            conversa.CON_ETAPA = EtapaConversa.AguardandoEmail;

            await _conversaRepository.Atualizar(conversa);

            await Responder(conversa.CON_TELEFONE, MensagensBot.PedirEmail(conversa.CON_NOME));
        }

        private async Task ProcessarEmail(Conversa conversa, string email)
        {
            if (!_clienteService.EmailValido(email))
            {
                await Responder(conversa.CON_TELEFONE, MensagensBot.EmailInvalido);
                return;
            }

            conversa.CON_EMAIL = email;
            conversa.CON_ETAPA = EtapaConversa.AguardandoCep;
            conversa.CON_ULTIMA_MENSAGEM = null;

            await _conversaRepository.Atualizar(conversa);

            await Responder(conversa.CON_TELEFONE, MensagensBot.PedirCep);
        }

        private async Task ProcessarCep(Conversa conversa, string texto)
        {
            var cep = ViaCepService.Normalizar(texto);
            if (cep == null)
            {
                await Responder(conversa.CON_TELEFONE, MensagensBot.CepInvalido);
                return;
            }
            var refazendo = EnderecoParcial.De(conversa.CON_ULTIMA_MENSAGEM).Refazendo;
            var r = await _cep.ConsultarAsync(cep);
            if (r.Situacao == SituacaoCep.NaoEncontrado)
            {
                await Responder(conversa.CON_TELEFONE, MensagensBot.CepNaoEncontrado);
                return;
            }
            var endereco = r.Endereco ?? new EnderecoParcial { Cep = cep };
            endereco.Refazendo = refazendo;
            conversa.CON_ULTIMA_MENSAGEM = endereco.ParaJson();
            conversa.CON_ETAPA = EtapaConversa.AguardandoNumero;
            await _conversaRepository.Atualizar(conversa);
            // CEP geral da cidade (sem logradouro): pede rua e número juntos.
            await Responder(conversa.CON_TELEFONE,
                r.Situacao != SituacaoCep.Encontrado ? MensagensBot.PedirNumeroERua
                : !string.IsNullOrEmpty(endereco.Logradouro) ? MensagensBot.PedirNumero(endereco)
                : MensagensBot.PedirRuaENumero(endereco));
        }

        private async Task ProcessarNumero(Conversa conversa, string texto)
        {
            texto = texto.Trim();
            if (texto.Length is 0 or > 120)
            {
                await Responder(conversa.CON_TELEFONE, MensagensBot.NumeroInvalido);
                return;
            }
            var endereco = EnderecoParcial.De(conversa.CON_ULTIMA_MENSAGEM);
            if (string.IsNullOrEmpty(endereco.Logradouro))
            {
                // ViaCEP estava fora: o texto inteiro é "rua número, complemento"
                endereco.Logradouro = texto;
                endereco.Numero = "";
                endereco.Complemento = "";
            }
            else
            {
                (endereco.Numero, endereco.Complemento) = EnderecoParcial.SepararNumero(texto);
            }
            conversa.CON_ULTIMA_MENSAGEM = endereco.ParaJson();
            conversa.CON_ETAPA = EtapaConversa.AguardandoFotoFachada;
            await _conversaRepository.Atualizar(conversa);
            await Responder(conversa.CON_TELEFONE, MensagensBot.PedirFotoFachada);
        }

        private async Task ProcessarEmAnalise(Conversa conversa, string texto)
        {
            if (conversa.CON_ULTIMA_MENSAGEM == MarcaRecusado)
            {
                var chaveAtendente = $"atendente:{conversa.CON_TELEFONE}";
                if (_cache.TryGetValue(chaveAtendente, out _))
                {
                    // Atendente humano já está falando com o cliente: só "1" (refazer) é tratado.
                    if (texto.Trim() != "1")
                        return;
                    _cache.Remove(chaveAtendente);
                }
                switch (texto.Trim())
                {
                    case "1":
                        conversa.CON_ETAPA = EtapaConversa.AguardandoCep;
                        conversa.CON_ULTIMA_MENSAGEM = MarcaRefazendo;
                        await _conversaRepository.Atualizar(conversa);
                        await Responder(conversa.CON_TELEFONE, MensagensBot.PedirCep);
                        return;
                    case "2":
                        _cache.Set(chaveAtendente, true, JanelaAvisoAnalise);
                        await Responder(conversa.CON_TELEFONE, MensagensBot.AtendenteVaiFalar);
                        return;
                    default:
                        var recusado = string.IsNullOrEmpty(conversa.CON_CPF) ? null : await _clienteService.BuscaPorCpf(conversa.CON_CPF);
                        await Responder(conversa.CON_TELEFONE, recusado?.CLI_MOTIVO_RECUSA is { Length: > 0 } motivo
                            ? MensagensBot.CadastroRecusado(motivo)
                            : MensagensBot.OpcaoRecusaInvalida);
                        return;
                }
            }
            var chave = $"aviso-analise:{conversa.CON_TELEFONE}";
            if (_cache.TryGetValue(chave, out _))
                return;
            _cache.Set(chave, true, JanelaAvisoAnalise);
            await Responder(conversa.CON_TELEFONE, MensagensBot.AindaEmAnalise);
        }

        // Foto é obrigatória: em qualquer falha a conversa fica em
        // AguardandoFotoFachada (sem Atualizar) e o cliente reenvia.
        private async Task ProcessarFotoFachada(Conversa conversa, MidiaRecebida? midia)
        {
            // Cliente já gravado numa tentativa anterior cujo Atualizar da conversa
            // falhou: só vincula, pra não duplicar o cadastro. Envio simultâneo de
            // várias fotos ainda pode duplicar — só UNIQUE em CLI_CPFCNPJ resolve.
            var endereco = EnderecoParcial.De(conversa.CON_ULTIMA_MENSAGEM);
            if (!endereco.Refazendo)
            {
                var existente = await _clienteService.BuscaPorCpf(conversa.CON_CPF!);
                if (existente != null)
                {
                    conversa.CON_CLICODIGO = existente.CLI_CODIGO;
                    conversa.CON_ETAPA = EtapaConversa.AguardandoAprovacao;
                    conversa.CON_ULTIMA_MENSAGEM = null;

                    await _conversaRepository.Atualizar(conversa);

                    await Responder(conversa.CON_TELEFONE, MensagensBot.CadastroEmAnalise);
                    return;
                }
            }

            if (midia == null || !TiposFotoAceitos.Contains(midia.ContentType))
            {
                await Responder(conversa.CON_TELEFONE, MensagensBot.FotoFormatoInvalido);
                return;
            }

            MidiaBaixada baixada;
            try
            {
                baixada = await _midiaService.BaixarAsync(midia.Url);
            }
            catch (MidiaMuitoGrandeException)
            {
                await Responder(conversa.CON_TELEFONE, MensagensBot.FotoMuitoGrande);
                return;
            }
            catch (ArgumentException)
            {
                // Host fora do Twilio/central só chega por webhook forjado; não loga a URL.
                _logger.LogWarning("MediaUrl de host não permitido recebida para {Telefone}", conversa.CON_TELEFONE);
                await Responder(conversa.CON_TELEFONE, MensagensBot.FotoNaoRecebida);
                return;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Falha ao baixar foto da fachada de {Telefone}", conversa.CON_TELEFONE);
                await Responder(conversa.CON_TELEFONE, MensagensBot.FotoNaoRecebida);
                return;
            }

            if (baixada.Conteudo.Length == 0)
            {
                await Responder(conversa.CON_TELEFONE, MensagensBot.FotoNaoRecebida);
                return;
            }

            // O telefone já é conhecido de forma confiável via CON_TELEFONE (o
            // "From" do Twilio, capturado desde a primeira mensagem) — pedir
            // pro cliente digitar de novo só introduzia divergência (erro de
            // digitação, número sem o 9 do celular etc.) entre CLI_TELEFONE e
            // CON_TELEFONE, o que duplicava o cadastro do lado da sincronização
            // com o Bling.
            var cliente = new Cliente
            {
                CLI_CODIGO = conversa.CON_CLICODIGO ?? 0,
                CLI_NOME = conversa.CON_NOME,
                CLI_EMAIL = conversa.CON_EMAIL,
                CLI_TELEFONE = NormalizarTelefoneCliente(conversa.CON_TELEFONE),
                CLI_CPFCNPJ = conversa.CON_CPF,
                CLI_CEP = endereco.Cep,
                CLI_LOGRADOURO = endereco.Logradouro,
                CLI_NUMERO = endereco.Numero,
                CLI_COMPLEMENTO = endereco.Complemento,
                CLI_BAIRRO = endereco.Bairro,
                CLI_CIDADE = endereco.Cidade,
                CLI_UF = endereco.Uf
            };

            // Content-type da mensagem do Twilio, já validado contra a lista aceita.
            var foto = new FotoCliente
            {
                FOT_CONTEUDO = baixada.Conteudo,
                FOT_CONTENT_TYPE = midia.ContentType,
                FOT_TAMANHO = baixada.Conteudo.Length,
                FOT_CREATED_AT = DateTime.Now
            };

            Cliente? desvio = null;
            try
            {
                int? codigoExistente = null;
                if (endereco.Refazendo)
                {
                    codigoExistente = conversa.CON_CLICODIGO;
                    if (!codigoExistente.HasValue && !string.IsNullOrEmpty(conversa.CON_CPF))
                        codigoExistente = (await _clienteService.BuscaPorCpf(conversa.CON_CPF))?.CLI_CODIGO;
                }

                if (codigoExistente.HasValue)
                {
                    conversa.CON_CLICODIGO = codigoExistente;
                    cliente.CLI_CODIGO = codigoExistente.Value;
                    if (!await _clienteService.RefazerCadastroAsync(cliente, foto))
                    {
                        // Não estava mais recusado (alguém decidiu no meio): segue o status atual.
                        var atual = await _clienteService.BuscaPorCpf(conversa.CON_CPF!);
                        if (atual != null && atual.CLI_STATUS_APROVACAO != StatusAprovacao.Pendente)
                            desvio = atual;
                    }
                }
                else
                {
                    conversa.CON_CLICODIGO = await _clienteService.CreateClienteComFotoAsync(cliente, foto);
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Falha ao gravar cadastro com foto para {Telefone}", conversa.CON_TELEFONE);
                await Responder(conversa.CON_TELEFONE, MensagensBot.ErroAoFinalizarCadastro);
                return;
            }

            if (desvio != null)
            {
                conversa.CON_CLICODIGO = desvio.CLI_CODIGO;
                await IrParaEtapaDoStatus(conversa, desvio);
                return;
            }

            conversa.CON_ETAPA = EtapaConversa.AguardandoAprovacao;
            conversa.CON_ULTIMA_MENSAGEM = null;

            await _conversaRepository.Atualizar(conversa);

            MarcarAvisoAnalise(conversa.CON_TELEFONE);
            await Responder(conversa.CON_TELEFONE, MensagensBot.CadastroEmAnalise);
        }

        // Espelha internal/clienteconversa/domain/telefone.go (NormalizarTelefoneCliente)
        // do lado bling-go: extrai só dígitos e remove o DDI 55 quando presente,
        // pra CLI_TELEFONE ficar no mesmo formato usado na sincronização com o
        // Bling ("11952793798", sem "whatsapp:+55" e sem exceder o varchar(20)
        // da coluna).
        private static string NormalizarTelefoneCliente(string numero)
        {
            var digitos = new string(numero.Where(char.IsDigit).ToArray());
            if ((digitos.Length == 12 || digitos.Length == 13) && digitos.StartsWith("55"))
            {
                return digitos[2..];
            }
            return digitos;
        }

        private async Task ProcessarMenu(Conversa conversa, string opcao)
        {
            if (!conversa.CON_CLICODIGO.HasValue)
            {
                conversa.CON_ETAPA = EtapaConversa.AguardandoCpf;
                await _conversaRepository.Atualizar(conversa);
                await Responder(conversa.CON_TELEFONE, MensagensBot.ErroIdentificacaoCliente);
                return;
            }
            if (conversa.CON_ETAPA != EtapaConversa.MenuCliente)
            {
                conversa.CON_ETAPA = EtapaConversa.MenuCliente; // etapa antiga (pedido por texto) cai no menu
                await _conversaRepository.Atualizar(conversa);
            }
            switch (opcao.Trim())
            {
                case "1":
                    await EnviarLink(conversa, null);
                    break;
                case "2":
                    var pedidos = await _pedidosCatalogo.UltimosAsync(conversa.CON_CLICODIGO.Value, 5);
                    await Responder(conversa.CON_TELEFONE, MensagensBot.MeusPedidos(pedidos));
                    break;
                default:
                    await Responder(conversa.CON_TELEFONE, MensagensBot.OpcaoInvalida);
                    break;
            }
        }

        private async Task EnviarLink(Conversa conversa, int? pedidoAlterar)
        {
            var link = await _integBlind.GerarLinkCatalogoAsync(conversa.CON_CLICODIGO!.Value, pedidoAlterar);
            var texto = link.Situacao switch
            {
                SituacaoLink.Ok when pedidoAlterar.HasValue => MensagensBot.LinkAlterar(link.Url!),
                SituacaoLink.Ok => MensagensBot.LinkCatalogo(link.Url!),
                SituacaoLink.ClienteSemAcesso => MensagensBot.CatalogoIndisponivel,
                _ => MensagensBot.CatalogoFalha
            };
            if (link.Situacao == SituacaoLink.ClienteSemAcesso)
                _logger.LogWarning("IntegBlind recusou link para o cliente {Cliente}", conversa.CON_CLICODIGO);
            await Responder(conversa.CON_TELEFONE, texto);
        }

        private async Task ProcessarConfirmacao(Conversa conversa, string opcao)
        {
            if (!conversa.CON_CLICODIGO.HasValue)
            {
                conversa.CON_ETAPA = EtapaConversa.AguardandoCpf;
                conversa.CON_PEDCODIGO = null;
                await _conversaRepository.Atualizar(conversa);
                await Responder(conversa.CON_TELEFONE, MensagensBot.ErroIdentificacaoCliente);
                return;
            }
            if (!conversa.CON_PEDCODIGO.HasValue)
            {
                await VoltarAoMenu(conversa, MensagensBot.PedidoIndisponivel);
                return;
            }
            var pedido = conversa.CON_PEDCODIGO.Value;
            var cliente = conversa.CON_CLICODIGO.Value;
            switch (opcao.Trim())
            {
                case "1":
                    var confirmado = await _pedidosCatalogo.ConfirmarAsync(pedido, cliente);
                    await VoltarAoMenu(conversa, confirmado ? MensagensBot.PedidoConfirmado : MensagensBot.PedidoIndisponivel);
                    break;
                case "2":
                    await EnviarLink(conversa, pedido);
                    break;
                case "3":
                    var cancelado = await _pedidosCatalogo.CancelarAsync(pedido, cliente);
                    await VoltarAoMenu(conversa, cancelado ? MensagensBot.PedidoCancelado : MensagensBot.PedidoIndisponivel);
                    break;
                default:
                    await Responder(conversa.CON_TELEFONE, MensagensBot.OpcaoConfirmacaoInvalida);
                    break;
            }
        }

        private async Task VoltarAoMenu(Conversa conversa, string mensagem)
        {
            conversa.CON_ETAPA = EtapaConversa.MenuCliente;
            conversa.CON_PEDCODIGO = null;
            await _conversaRepository.Atualizar(conversa);
            await Responder(conversa.CON_TELEFONE, mensagem);
        }
    }
}
