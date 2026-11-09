using API_WHATSAPP_SELLER.Exceptions;
using API_WHATSAPP_SELLER.Interfaces;
using API_WHATSAPP_SELLER.Models;
using API_WHATSAPP_SELLER.Models.Enum;
using API_WHATSAPP_SELLER.Services;
using FluentAssertions;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;

namespace API_WHATSAPP_SELLER.Tests.Services
{
    public class BotServiceTests
    {
        private readonly Mock<IEnvioMensagemService> _envioServiceMock = new();
        private readonly Mock<IConversaRepository> _conversaRepositoryMock = new();
        private readonly Mock<IClienteService> _clienteServiceMock = new();
        private readonly Mock<IClienteRepository> _clienteRepositoryMock = new();
        private readonly Mock<IMidiaService> _midiaServiceMock = new();
        private readonly Mock<ICepService> _cepMock = new();
        private readonly Mock<IIntegBlindClient> _integBlindMock = new();
        private readonly Mock<IPedidoCatalogoRepository> _pedidosCatalogoMock = new();
        private readonly IMemoryCache _cache = new MemoryCache(new MemoryCacheOptions());
        private readonly BotService _sut;

        public BotServiceTests()
        {
            _sut = new BotService(
                _envioServiceMock.Object,
                _conversaRepositoryMock.Object,
                _clienteServiceMock.Object,
                _clienteRepositoryMock.Object,
                _midiaServiceMock.Object,
                _cepMock.Object,
                _integBlindMock.Object,
                _pedidosCatalogoMock.Object,
                _cache,
                NullLogger<BotService>.Instance);

            // Fakes simplificados (mais permissivos que as regras reais em ClienteService,
            // que tem cobertura propria em ClienteServiceTests.cs) — aqui so precisamos de
            // um comportamento previsivel para testar a orquestracao do BotService.
            _clienteServiceMock
                .Setup(s => s.TryNormalizarCpfCnpj(It.IsAny<string>(), out It.Ref<string>.IsAny))
                .Returns((string input, out string normalizado) =>
                {
                    normalizado = new string(input.Where(char.IsDigit).ToArray());
                    return normalizado.Length == 11 || normalizado.Length == 14;
                });

            _clienteServiceMock.Setup(s => s.EmailValido(It.IsAny<string>()))
                .Returns<string>(email => !string.IsNullOrWhiteSpace(email) && email.Contains('@') && email.Contains('.'));

            _clienteServiceMock.Setup(s => s.NomeValido(It.IsAny<string>()))
                .Returns<string>(nome => !string.IsNullOrWhiteSpace(nome));
        }

        private static Conversa NovaConversa(EtapaConversa etapa, string telefone = "11999999999")
        {
            return new Conversa { CON_TELEFONE = telefone, CON_ETAPA = etapa };
        }

        private Task Enviar(string telefone, string texto, MidiaRecebida? midia = null)
        {
            return _sut.ProcessarMensagem(new MensagemRecebida { Telefone = telefone, Texto = texto, Midia = midia });
        }

        private const string UrlFoto = "https://api.twilio.com/media/ME1";

        private static MidiaRecebida Foto(string contentType = "image/jpeg")
        {
            return new MidiaRecebida { Url = UrlFoto, ContentType = contentType };
        }

        private Conversa ConversaAguardandoFoto()
        {
            var conversa = NovaConversa(EtapaConversa.AguardandoFotoFachada);
            conversa.CON_CPF = "12345678900";
            conversa.CON_NOME = "Fulano";
            conversa.CON_EMAIL = "fulano@teste.com";
            _conversaRepositoryMock.Setup(r => r.BuscaPorTelefone(conversa.CON_TELEFONE)).ReturnsAsync(conversa);
            return conversa;
        }

        [Fact]
        public async Task ProcessarMensagem_TelefoneNovo_IniciaConversaAguardandoCpf()
        {
            _conversaRepositoryMock.Setup(r => r.BuscaPorTelefone("11999999999")).ReturnsAsync((Conversa?)null);

            await Enviar("11999999999", "oi");

            _conversaRepositoryMock.Verify(r => r.Criar(It.Is<Conversa>(c => c.CON_ETAPA == EtapaConversa.AguardandoCpf)), Times.Once);
        }

        [Fact]
        public async Task ProcessarMensagem_CpfJaCadastrado_PulaDireitoParaMenuCliente()
        {
            var conversa = NovaConversa(EtapaConversa.AguardandoCpf);
            _conversaRepositoryMock.Setup(r => r.BuscaPorTelefone(conversa.CON_TELEFONE)).ReturnsAsync(conversa);
            _clienteServiceMock.Setup(s => s.BuscaPorCpf("12345678900"))
                .ReturnsAsync(new Cliente { CLI_CODIGO = 1, CLI_NOME = "Fulano", CLI_CPFCNPJ = "12345678900", CLI_STATUS_APROVACAO = StatusAprovacao.Aprovado });

            await Enviar(conversa.CON_TELEFONE, "12345678900");

            conversa.CON_ETAPA.Should().Be(EtapaConversa.MenuCliente);
            _conversaRepositoryMock.Verify(r => r.Atualizar(It.Is<Conversa>(c => c.CON_ETAPA == EtapaConversa.MenuCliente)), Times.Once);
        }

        [Fact]
        public async Task ProcessarMensagem_CpfNaoEncontradoMasTelefoneCadastrado_UsaDadosDoClienteExistente()
        {
            var conversa = NovaConversa(EtapaConversa.AguardandoCpf, telefone: "whatsapp:+5511999999999");
            _conversaRepositoryMock.Setup(r => r.BuscaPorTelefone(conversa.CON_TELEFONE)).ReturnsAsync(conversa);
            _clienteServiceMock.Setup(s => s.BuscaPorCpf("98765432100")).ReturnsAsync((Cliente?)null);
            _clienteRepositoryMock.Setup(r => r.GetByTelefoneAsync("11999999999"))
                .ReturnsAsync(new Cliente { CLI_CODIGO = 5, CLI_NOME = "Ciclana", CLI_CPFCNPJ = "11122233344", CLI_STATUS_APROVACAO = StatusAprovacao.Aprovado });

            await Enviar(conversa.CON_TELEFONE, "98765432100");

            conversa.CON_ETAPA.Should().Be(EtapaConversa.MenuCliente);
            conversa.CON_CPF.Should().Be("11122233344");
            conversa.CON_CLICODIGO.Should().Be(5);
            _clienteRepositoryMock.Verify(r => r.GetByTelefoneAsync("11999999999"), Times.Once);
        }

        [Fact]
        public async Task ProcessarMensagem_CpfETelefoneNaoEncontrados_SegueParaAguardandoNome()
        {
            var conversa = NovaConversa(EtapaConversa.AguardandoCpf);
            _conversaRepositoryMock.Setup(r => r.BuscaPorTelefone(conversa.CON_TELEFONE)).ReturnsAsync(conversa);
            _clienteServiceMock.Setup(s => s.BuscaPorCpf("98765432100")).ReturnsAsync((Cliente?)null);
            _clienteRepositoryMock.Setup(r => r.GetByTelefoneAsync(It.IsAny<string>())).ReturnsAsync((Cliente?)null);

            await Enviar(conversa.CON_TELEFONE, "98765432100");

            conversa.CON_ETAPA.Should().Be(EtapaConversa.AguardandoNome);
        }

        [Fact]
        public async Task ProcessarMensagem_CpfInvalido_PermaneceAguardandoCpf()
        {
            var conversa = NovaConversa(EtapaConversa.AguardandoCpf);
            _conversaRepositoryMock.Setup(r => r.BuscaPorTelefone(conversa.CON_TELEFONE)).ReturnsAsync(conversa);

            await Enviar(conversa.CON_TELEFONE, "123");

            conversa.CON_ETAPA.Should().Be(EtapaConversa.AguardandoCpf);
            _conversaRepositoryMock.Verify(r => r.Atualizar(It.IsAny<Conversa>()), Times.Never);
        }

        [Fact]
        public async Task ProcessarMensagem_EmailInvalido_PermaneceAguardandoEmail()
        {
            var conversa = NovaConversa(EtapaConversa.AguardandoEmail);
            _conversaRepositoryMock.Setup(r => r.BuscaPorTelefone(conversa.CON_TELEFONE)).ReturnsAsync(conversa);

            await Enviar(conversa.CON_TELEFONE, "emailinvalido");

            conversa.CON_ETAPA.Should().Be(EtapaConversa.AguardandoEmail);
            _clienteServiceMock.Verify(s => s.CreateClienteAsync(It.IsAny<Cliente>()), Times.Never);
        }

        [Fact]
        public async Task ProcessarMensagem_OpcaoMenuInvalida_EtapaNaoMuda()
        {
            var conversa = NovaConversa(EtapaConversa.MenuCliente);
            conversa.CON_CLICODIGO = 9;
            _conversaRepositoryMock.Setup(r => r.BuscaPorTelefone(conversa.CON_TELEFONE)).ReturnsAsync(conversa);

            await Enviar(conversa.CON_TELEFONE, "9");

            conversa.CON_ETAPA.Should().Be(EtapaConversa.MenuCliente);
            _conversaRepositoryMock.Verify(r => r.Atualizar(It.IsAny<Conversa>()), Times.Never);
        }

        [Fact]
        public async Task ProcessarMensagem_EmailValido_VaiParaAguardandoCepSemCriarCliente()
        {
            var conversa = NovaConversa(EtapaConversa.AguardandoEmail);
            _conversaRepositoryMock.Setup(r => r.BuscaPorTelefone(conversa.CON_TELEFONE)).ReturnsAsync(conversa);

            await Enviar(conversa.CON_TELEFONE, "fulano@teste.com");

            conversa.CON_ETAPA.Should().Be(EtapaConversa.AguardandoCep);
            conversa.CON_EMAIL.Should().Be("fulano@teste.com");
            _conversaRepositoryMock.Verify(r => r.Atualizar(conversa), Times.Once);
            _clienteServiceMock.Verify(s => s.CreateClienteAsync(It.IsAny<Cliente>()), Times.Never);
            _clienteServiceMock.Verify(s => s.CreateClienteComFotoAsync(It.IsAny<Cliente>(), It.IsAny<FotoCliente>()), Times.Never);
            _envioServiceMock.Verify(t => t.EnviarMensagem(conversa.CON_TELEFONE, MensagensBot.PedirCep), Times.Once);
        }

        [Fact]
        public async Task ProcessarMensagem_FotoSemMidia_PedeFotoENaoBaixa()
        {
            var conversa = ConversaAguardandoFoto();

            await Enviar(conversa.CON_TELEFONE, "não tenho foto");

            conversa.CON_ETAPA.Should().Be(EtapaConversa.AguardandoFotoFachada);
            _midiaServiceMock.Verify(m => m.BaixarAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
            _conversaRepositoryMock.Verify(r => r.Atualizar(It.IsAny<Conversa>()), Times.Never);
            _envioServiceMock.Verify(t => t.EnviarMensagem(conversa.CON_TELEFONE, MensagensBot.FotoFormatoInvalido), Times.Once);
        }

        [Theory]
        [InlineData("application/pdf")]
        [InlineData("video/mp4")]
        public async Task ProcessarMensagem_FotoTipoNaoAceito_RejeitaSemBaixar(string contentType)
        {
            var conversa = ConversaAguardandoFoto();

            await Enviar(conversa.CON_TELEFONE, "", Foto(contentType));

            conversa.CON_ETAPA.Should().Be(EtapaConversa.AguardandoFotoFachada);
            _midiaServiceMock.Verify(m => m.BaixarAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
            _envioServiceMock.Verify(t => t.EnviarMensagem(conversa.CON_TELEFONE, MensagensBot.FotoFormatoInvalido), Times.Once);
        }

        [Fact]
        public async Task ProcessarMensagem_FotoDownloadFalha_PedeReenvioENaoCriaCliente()
        {
            var conversa = ConversaAguardandoFoto();
            _midiaServiceMock.Setup(m => m.BaixarAsync(UrlFoto, It.IsAny<CancellationToken>()))
                .ThrowsAsync(new HttpRequestException("500"));

            await Enviar(conversa.CON_TELEFONE, "", Foto());

            conversa.CON_ETAPA.Should().Be(EtapaConversa.AguardandoFotoFachada);
            _clienteServiceMock.Verify(s => s.CreateClienteComFotoAsync(It.IsAny<Cliente>(), It.IsAny<FotoCliente>()), Times.Never);
            _conversaRepositoryMock.Verify(r => r.Atualizar(It.IsAny<Conversa>()), Times.Never);
            _envioServiceMock.Verify(t => t.EnviarMensagem(conversa.CON_TELEFONE, MensagensBot.FotoNaoRecebida), Times.Once);
        }

        [Fact]
        public async Task ProcessarMensagem_FotoUrlForaDoTwilio_PedeReenvioENaoCriaCliente()
        {
            var conversa = ConversaAguardandoFoto();
            _midiaServiceMock.Setup(m => m.BaixarAsync(UrlFoto, It.IsAny<CancellationToken>()))
                .ThrowsAsync(new ArgumentException("URL de mídia inválida.", "url"));

            await Enviar(conversa.CON_TELEFONE, "", Foto());

            conversa.CON_ETAPA.Should().Be(EtapaConversa.AguardandoFotoFachada);
            _clienteServiceMock.Verify(s => s.CreateClienteComFotoAsync(It.IsAny<Cliente>(), It.IsAny<FotoCliente>()), Times.Never);
            _conversaRepositoryMock.Verify(r => r.Atualizar(It.IsAny<Conversa>()), Times.Never);
            _envioServiceMock.Verify(t => t.EnviarMensagem(conversa.CON_TELEFONE, MensagensBot.FotoNaoRecebida), Times.Once);
        }

        [Fact]
        public async Task ProcessarMensagem_FotoDownloadVazio_PedeReenvioENaoCriaCliente()
        {
            var conversa = ConversaAguardandoFoto();
            _midiaServiceMock.Setup(m => m.BaixarAsync(UrlFoto, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new MidiaBaixada { Conteudo = Array.Empty<byte>(), ContentType = "image/jpeg" });

            await Enviar(conversa.CON_TELEFONE, "", Foto());

            conversa.CON_ETAPA.Should().Be(EtapaConversa.AguardandoFotoFachada);
            _clienteServiceMock.Verify(s => s.CreateClienteComFotoAsync(It.IsAny<Cliente>(), It.IsAny<FotoCliente>()), Times.Never);
            _conversaRepositoryMock.Verify(r => r.Atualizar(It.IsAny<Conversa>()), Times.Never);
            _envioServiceMock.Verify(t => t.EnviarMensagem(conversa.CON_TELEFONE, MensagensBot.FotoNaoRecebida), Times.Once);
        }

        [Fact]
        public async Task ProcessarMensagem_FotoComClienteJaCriadoPorCpf_VinculaSemBaixarNemCriar()
        {
            var conversa = ConversaAguardandoFoto();
            _clienteServiceMock.Setup(s => s.BuscaPorCpf("12345678900"))
                .ReturnsAsync(new Cliente { CLI_CODIGO = 77, CLI_NOME = "Fulano" });

            await Enviar(conversa.CON_TELEFONE, "", Foto());

            conversa.CON_CLICODIGO.Should().Be(77);
            conversa.CON_ETAPA.Should().Be(EtapaConversa.AguardandoAprovacao);
            _conversaRepositoryMock.Verify(r => r.Atualizar(conversa), Times.Once);
            _midiaServiceMock.Verify(m => m.BaixarAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
            _clienteServiceMock.Verify(s => s.CreateClienteComFotoAsync(It.IsAny<Cliente>(), It.IsAny<FotoCliente>()), Times.Never);
            _envioServiceMock.Verify(t => t.EnviarMensagem(conversa.CON_TELEFONE, MensagensBot.CadastroEmAnalise), Times.Once);
        }

        [Fact]
        public async Task ProcessarMensagem_FotoContentTypeMaiusculo_Aceita()
        {
            var conversa = ConversaAguardandoFoto();
            _midiaServiceMock.Setup(m => m.BaixarAsync(UrlFoto, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new MidiaBaixada { Conteudo = new byte[] { 1 }, ContentType = "image/jpeg" });
            _clienteServiceMock.Setup(s => s.CreateClienteComFotoAsync(It.IsAny<Cliente>(), It.IsAny<FotoCliente>()))
                .ReturnsAsync(42);

            await Enviar(conversa.CON_TELEFONE, "", Foto("IMAGE/JPEG"));

            conversa.CON_CLICODIGO.Should().Be(42);
            conversa.CON_ETAPA.Should().Be(EtapaConversa.AguardandoAprovacao);
        }

        [Fact]
        public async Task ProcessarMensagem_FotoMuitoGrande_AvisaENaoCriaCliente()
        {
            var conversa = ConversaAguardandoFoto();
            _midiaServiceMock.Setup(m => m.BaixarAsync(UrlFoto, It.IsAny<CancellationToken>()))
                .ThrowsAsync(new MidiaMuitoGrandeException(MidiaService.TamanhoMaximoBytes));

            await Enviar(conversa.CON_TELEFONE, "", Foto());

            conversa.CON_ETAPA.Should().Be(EtapaConversa.AguardandoFotoFachada);
            _clienteServiceMock.Verify(s => s.CreateClienteComFotoAsync(It.IsAny<Cliente>(), It.IsAny<FotoCliente>()), Times.Never);
            _conversaRepositoryMock.Verify(r => r.Atualizar(It.IsAny<Conversa>()), Times.Never);
            _envioServiceMock.Verify(t => t.EnviarMensagem(conversa.CON_TELEFONE, MensagensBot.FotoMuitoGrande), Times.Once);
        }

        [Fact]
        public async Task ProcessarMensagem_FotoCriacaoClienteFalha_AvisaEMantemEtapa()
        {
            var conversa = ConversaAguardandoFoto();
            _midiaServiceMock.Setup(m => m.BaixarAsync(UrlFoto, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new MidiaBaixada { Conteudo = new byte[] { 1 }, ContentType = "image/jpeg" });
            _clienteServiceMock.Setup(s => s.CreateClienteComFotoAsync(It.IsAny<Cliente>(), It.IsAny<FotoCliente>()))
                .ThrowsAsync(new InvalidOperationException("db fora"));

            await Enviar(conversa.CON_TELEFONE, "", Foto());

            conversa.CON_ETAPA.Should().Be(EtapaConversa.AguardandoFotoFachada);
            conversa.CON_CLICODIGO.Should().BeNull();
            _conversaRepositoryMock.Verify(r => r.Atualizar(It.IsAny<Conversa>()), Times.Never);
            _envioServiceMock.Verify(t => t.EnviarMensagem(conversa.CON_TELEFONE, MensagensBot.ErroAoFinalizarCadastro), Times.Once);
        }

        [Fact]
        public async Task ProcessarMensagem_FotoValida_CriaClienteComFotoEVaiParaAnalise()
        {
            var conversa = ConversaAguardandoFoto();
            var bytes = new byte[] { 1, 2, 3 };
            _midiaServiceMock.Setup(m => m.BaixarAsync(UrlFoto, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new MidiaBaixada { Conteudo = bytes, ContentType = "image/jpeg" });
            _clienteServiceMock.Setup(s => s.CreateClienteComFotoAsync(It.IsAny<Cliente>(), It.IsAny<FotoCliente>()))
                .ReturnsAsync(42);

            await Enviar(conversa.CON_TELEFONE, "", Foto("image/png"));

            _clienteServiceMock.Verify(s => s.CreateClienteComFotoAsync(
                It.Is<Cliente>(c =>
                    c.CLI_NOME == "Fulano" &&
                    c.CLI_EMAIL == "fulano@teste.com" &&
                    c.CLI_CPFCNPJ == "12345678900" &&
                    c.CLI_TELEFONE == "11999999999"),
                It.Is<FotoCliente>(f =>
                    f.FOT_CONTEUDO == bytes &&
                    f.FOT_CONTENT_TYPE == "image/png" &&
                    f.FOT_TAMANHO == 3)), Times.Once);
            conversa.CON_CLICODIGO.Should().Be(42);
            conversa.CON_ETAPA.Should().Be(EtapaConversa.AguardandoAprovacao);
            _conversaRepositoryMock.Verify(r => r.Atualizar(conversa), Times.Once);
            _envioServiceMock.Verify(t => t.EnviarMensagem(conversa.CON_TELEFONE, MensagensBot.CadastroEmAnalise), Times.Once);
        }

        [Fact]
        public async Task FluxoFeliz_TelefoneNovoAteAguardandoAprovacao()
        {
            var telefone = "11988887777";

            _conversaRepositoryMock.Setup(r => r.BuscaPorTelefone(telefone)).ReturnsAsync((Conversa?)null);
            await Enviar(telefone, "oi");
            var conversa = new Conversa { CON_TELEFONE = telefone, CON_ETAPA = EtapaConversa.AguardandoCpf };
            _conversaRepositoryMock.Setup(r => r.BuscaPorTelefone(telefone)).ReturnsAsync(conversa);

            _clienteServiceMock.Setup(s => s.BuscaPorCpf("12345678900")).ReturnsAsync((Cliente?)null);
            _clienteRepositoryMock.Setup(r => r.GetByTelefoneAsync(It.IsAny<string>())).ReturnsAsync((Cliente?)null);
            await Enviar(telefone, "12345678900");
            conversa.CON_ETAPA.Should().Be(EtapaConversa.AguardandoNome);

            await Enviar(telefone, "Fulano de Tal");
            conversa.CON_ETAPA.Should().Be(EtapaConversa.AguardandoEmail);

            await Enviar(telefone, "fulano@teste.com");
            conversa.CON_ETAPA.Should().Be(EtapaConversa.AguardandoCep);

            _cepMock.Setup(c => c.ConsultarAsync("98801000")).ReturnsAsync(new ResultadoCep(SituacaoCep.Encontrado,
                new EnderecoParcial { Cep = "98801000", Logradouro = "Rua A", Bairro = "Centro", Cidade = "Santo Ângelo", Uf = "RS" }));
            await Enviar(telefone, "98801000");
            conversa.CON_ETAPA.Should().Be(EtapaConversa.AguardandoNumero);

            await Enviar(telefone, "123");
            conversa.CON_ETAPA.Should().Be(EtapaConversa.AguardandoFotoFachada);

            _midiaServiceMock.Setup(m => m.BaixarAsync(UrlFoto, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new MidiaBaixada { Conteudo = new byte[] { 1 }, ContentType = "image/jpeg" });
            _clienteServiceMock.Setup(s => s.CreateClienteComFotoAsync(It.IsAny<Cliente>(), It.IsAny<FotoCliente>())).ReturnsAsync(42);
            await Enviar(telefone, "", Foto());
            conversa.CON_ETAPA.Should().Be(EtapaConversa.AguardandoAprovacao);
            conversa.CON_CLICODIGO.Should().Be(42);
        }

        [Fact]
        public async Task ProcessarMensagem_FalhaNoEnvio_NaoPropagaEGravaConversa()
        {
            var conversa = NovaConversa(EtapaConversa.AguardandoNome);
            _conversaRepositoryMock.Setup(r => r.BuscaPorTelefone(conversa.CON_TELEFONE)).ReturnsAsync(conversa);
            _envioServiceMock
                .Setup(t => t.EnviarMensagem(It.IsAny<string>(), It.IsAny<string>()))
                .ThrowsAsync(new InvalidOperationException("Central respondeu 502"));

            var act = () => Enviar(conversa.CON_TELEFONE, "Fulano");

            await act.Should().NotThrowAsync();
            _conversaRepositoryMock.Verify(r => r.Atualizar(It.Is<Conversa>(c => c.CON_ETAPA == EtapaConversa.AguardandoEmail)), Times.Once);
        }

        [Fact]
        public async Task EncerrarConversa_ConversaAtiva_MarcaFinalizadaSemMudarEtapa()
        {
            var conversa = NovaConversa(EtapaConversa.NovoPedido, telefone: "whatsapp:+5511999999999");
            conversa.CON_CLICODIGO = 7;
            _conversaRepositoryMock.Setup(r => r.BuscaPorTelefone(conversa.CON_TELEFONE)).ReturnsAsync(conversa);

            await _sut.EncerrarConversa(conversa.CON_TELEFONE);

            _conversaRepositoryMock.Verify(r => r.Atualizar(It.Is<Conversa>(c =>
                c.CON_STATUS == StatusConversa.Finalizada &&
                c.CON_ETAPA == EtapaConversa.NovoPedido &&
                c.CON_CLICODIGO == 7)), Times.Once);
            _envioServiceMock.Verify(t => t.EnviarMensagem(It.IsAny<string>(), It.IsAny<string>()), Times.Never);
        }

        [Fact]
        public async Task EncerrarConversa_ConversaInexistente_NaoFazNada()
        {
            _conversaRepositoryMock.Setup(r => r.BuscaPorTelefone(It.IsAny<string>())).ReturnsAsync((Conversa?)null);

            await _sut.EncerrarConversa("whatsapp:+5511999999999");

            _conversaRepositoryMock.Verify(r => r.Atualizar(It.IsAny<Conversa>()), Times.Never);
            _conversaRepositoryMock.Verify(r => r.Criar(It.IsAny<Conversa>()), Times.Never);
        }

        [Fact]
        public async Task EncerrarConversa_JaFinalizada_NaoGravaDeNovo()
        {
            var conversa = NovaConversa(EtapaConversa.MenuCliente);
            conversa.CON_STATUS = StatusConversa.Finalizada;
            _conversaRepositoryMock.Setup(r => r.BuscaPorTelefone(conversa.CON_TELEFONE)).ReturnsAsync(conversa);

            await _sut.EncerrarConversa(conversa.CON_TELEFONE);

            _conversaRepositoryMock.Verify(r => r.Atualizar(It.IsAny<Conversa>()), Times.Never);
        }

        [Fact]
        public async Task ProcessarMensagem_FinalizadaComCliente_ReabreNoMenuEIgnoraTexto()
        {
            var conversa = NovaConversa(EtapaConversa.NovoPedido);
            conversa.CON_STATUS = StatusConversa.Finalizada;
            conversa.CON_CLICODIGO = 7;
            _conversaRepositoryMock.Setup(r => r.BuscaPorTelefone(conversa.CON_TELEFONE)).ReturnsAsync(conversa);

            await Enviar(conversa.CON_TELEFONE, "1x sorvete de chocolate");

            _conversaRepositoryMock.Verify(r => r.Atualizar(It.Is<Conversa>(c =>
                c.CON_STATUS == StatusConversa.Ativa &&
                c.CON_ETAPA == EtapaConversa.MenuCliente)), Times.Once);
            _envioServiceMock.Verify(t => t.EnviarMensagem(
                conversa.CON_TELEFONE,
                It.Is<string>(m => m.EndsWith(MensagensBot.Menu))), Times.Once);
        }

        [Fact]
        public async Task ProcessarMensagem_FinalizadaSemCliente_ReabrePedindoCpf()
        {
            var conversa = NovaConversa(EtapaConversa.AguardandoEmail);
            conversa.CON_STATUS = StatusConversa.Finalizada;
            _conversaRepositoryMock.Setup(r => r.BuscaPorTelefone(conversa.CON_TELEFONE)).ReturnsAsync(conversa);

            await Enviar(conversa.CON_TELEFONE, "fulano@teste.com");

            _conversaRepositoryMock.Verify(r => r.Atualizar(It.Is<Conversa>(c =>
                c.CON_STATUS == StatusConversa.Ativa &&
                c.CON_ETAPA == EtapaConversa.AguardandoCpf)), Times.Once);
            _envioServiceMock.Verify(t => t.EnviarMensagem(
                conversa.CON_TELEFONE,
                It.Is<string>(m => m.EndsWith(MensagensBot.PedidoCpf))), Times.Once);
        }

        [Fact]
        public async Task ProcessarMensagem_Cancelada_TambemReabre()
        {
            var conversa = NovaConversa(EtapaConversa.MenuCliente);
            conversa.CON_STATUS = StatusConversa.Cancelada;
            conversa.CON_CLICODIGO = 7;
            _conversaRepositoryMock.Setup(r => r.BuscaPorTelefone(conversa.CON_TELEFONE)).ReturnsAsync(conversa);

            await Enviar(conversa.CON_TELEFONE, "2");

            conversa.CON_STATUS.Should().Be(StatusConversa.Ativa);
            conversa.CON_ETAPA.Should().Be(EtapaConversa.MenuCliente);
        }

        [Fact]
        public async Task Email_Valido_PedeCep()
        {
            var conversa = NovaConversa(EtapaConversa.AguardandoEmail);
            _conversaRepositoryMock.Setup(r => r.BuscaPorTelefone(conversa.CON_TELEFONE)).ReturnsAsync(conversa);

            await Enviar(conversa.CON_TELEFONE, "a@b.com");

            conversa.CON_ETAPA.Should().Be(EtapaConversa.AguardandoCep);
            _envioServiceMock.Verify(e => e.EnviarMensagem(conversa.CON_TELEFONE, MensagensBot.PedirCep), Times.Once);
        }

        [Fact]
        public async Task Cep_Encontrado_GuardaEnderecoEPedeNumero()
        {
            var conversa = NovaConversa(EtapaConversa.AguardandoCep);
            _conversaRepositoryMock.Setup(r => r.BuscaPorTelefone(conversa.CON_TELEFONE)).ReturnsAsync(conversa);
            var end = new EnderecoParcial { Cep = "98801000", Logradouro = "Rua A", Bairro = "Centro", Cidade = "Santo Ângelo", Uf = "RS" };
            _cepMock.Setup(c => c.ConsultarAsync("98801000")).ReturnsAsync(new ResultadoCep(SituacaoCep.Encontrado, end));

            await Enviar(conversa.CON_TELEFONE, "98801-000");

            conversa.CON_ETAPA.Should().Be(EtapaConversa.AguardandoNumero);
            EnderecoParcial.De(conversa.CON_ULTIMA_MENSAGEM).Cidade.Should().Be("Santo Ângelo");
        }

        [Fact]
        public async Task Cep_Invalido_E_NaoEncontrado_PermanecemNaEtapa()
        {
            var conversa = NovaConversa(EtapaConversa.AguardandoCep);
            _conversaRepositoryMock.Setup(r => r.BuscaPorTelefone(conversa.CON_TELEFONE)).ReturnsAsync(conversa);
            _cepMock.Setup(c => c.ConsultarAsync("00000000")).ReturnsAsync(new ResultadoCep(SituacaoCep.NaoEncontrado, null));

            await Enviar(conversa.CON_TELEFONE, "123");
            await Enviar(conversa.CON_TELEFONE, "00000000");

            conversa.CON_ETAPA.Should().Be(EtapaConversa.AguardandoCep);
            _envioServiceMock.Verify(e => e.EnviarMensagem(conversa.CON_TELEFONE, MensagensBot.CepInvalido), Times.Once);
            _envioServiceMock.Verify(e => e.EnviarMensagem(conversa.CON_TELEFONE, MensagensBot.CepNaoEncontrado), Times.Once);
        }

        [Fact]
        public async Task Cep_ViaCepFora_AceitaCepEPedeRuaENumero()
        {
            var conversa = NovaConversa(EtapaConversa.AguardandoCep);
            _conversaRepositoryMock.Setup(r => r.BuscaPorTelefone(conversa.CON_TELEFONE)).ReturnsAsync(conversa);
            _cepMock.Setup(c => c.ConsultarAsync("98801000")).ReturnsAsync(new ResultadoCep(SituacaoCep.Indisponivel, null));

            await Enviar(conversa.CON_TELEFONE, "98801000");

            conversa.CON_ETAPA.Should().Be(EtapaConversa.AguardandoNumero);
            EnderecoParcial.De(conversa.CON_ULTIMA_MENSAGEM).Cep.Should().Be("98801000");
            _envioServiceMock.Verify(e => e.EnviarMensagem(conversa.CON_TELEFONE, MensagensBot.PedirNumeroERua), Times.Once);
        }

        [Fact]
        public async Task Numero_GuardaEPedeFoto()
        {
            var conversa = NovaConversa(EtapaConversa.AguardandoNumero);
            conversa.CON_ULTIMA_MENSAGEM = new EnderecoParcial { Cep = "98801000", Logradouro = "Rua A" }.ParaJson();
            _conversaRepositoryMock.Setup(r => r.BuscaPorTelefone(conversa.CON_TELEFONE)).ReturnsAsync(conversa);

            await Enviar(conversa.CON_TELEFONE, "123, sala 2");

            conversa.CON_ETAPA.Should().Be(EtapaConversa.AguardandoFotoFachada);
            conversa.CON_ULTIMA_MENSAGEM.Should().Contain("\"Numero\":\"123\"").And.Contain("sala 2");
        }

        [Fact]
        public async Task Foto_CriaClientePendenteComEnderecoEAvisaAnalise()
        {
            var conversa = ConversaAguardandoFoto();
            conversa.CON_ULTIMA_MENSAGEM = new EnderecoParcial { Cep = "98801000", Logradouro = "Rua A", Numero = "123",
                Complemento = "sala 2", Bairro = "Centro", Cidade = "Santo Ângelo", Uf = "RS" }.ParaJson();
            _midiaServiceMock.Setup(m => m.BaixarAsync(UrlFoto, It.IsAny<CancellationToken>())).ReturnsAsync(new MidiaBaixada { Conteudo = new byte[] { 1 } });
            _clienteServiceMock.Setup(s => s.CreateClienteComFotoAsync(It.IsAny<Cliente>(), It.IsAny<FotoCliente>())).ReturnsAsync(9);

            await Enviar(conversa.CON_TELEFONE, "", Foto());

            _clienteServiceMock.Verify(s => s.CreateClienteComFotoAsync(
                It.Is<Cliente>(c => c.CLI_CEP == "98801000" && c.CLI_NUMERO == "123" && c.CLI_CIDADE == "Santo Ângelo"),
                It.IsAny<FotoCliente>()), Times.Once);
            conversa.CON_ETAPA.Should().Be(EtapaConversa.AguardandoAprovacao);
            conversa.CON_CLICODIGO.Should().Be(9);
            _envioServiceMock.Verify(e => e.EnviarMensagem(conversa.CON_TELEFONE, MensagensBot.CadastroEmAnalise), Times.Once);
        }

        [Theory]
        [InlineData(StatusAprovacao.Aprovado, EtapaConversa.MenuCliente)]
        [InlineData(StatusAprovacao.Pendente, EtapaConversa.AguardandoAprovacao)]
        [InlineData(StatusAprovacao.Recusado, EtapaConversa.AguardandoAprovacao)]
        public async Task Cpf_ClienteExistente_VaiParaEtapaDoStatus(string status, EtapaConversa esperada)
        {
            var conversa = NovaConversa(EtapaConversa.AguardandoCpf);
            _conversaRepositoryMock.Setup(r => r.BuscaPorTelefone(conversa.CON_TELEFONE)).ReturnsAsync(conversa);
            _clienteServiceMock.Setup(s => s.BuscaPorCpf("12345678900")).ReturnsAsync(new Cliente
            { CLI_CODIGO = 1, CLI_NOME = "F", CLI_CPFCNPJ = "12345678900", CLI_STATUS_APROVACAO = status, CLI_MOTIVO_RECUSA = "CNPJ baixado" });

            await Enviar(conversa.CON_TELEFONE, "12345678900");

            conversa.CON_ETAPA.Should().Be(esperada);
            if (status == StatusAprovacao.Recusado)
            {
                conversa.CON_ULTIMA_MENSAGEM.Should().Be(BotService.MarcaRecusado);
                _envioServiceMock.Verify(e => e.EnviarMensagem(conversa.CON_TELEFONE, MensagensBot.CadastroRecusado("CNPJ baixado")), Times.Once);
            }
        }

        [Fact]
        public async Task EmAnalise_RespondeNoMaximoUmaVezACada30Min()
        {
            var conversa = NovaConversa(EtapaConversa.AguardandoAprovacao);
            conversa.CON_CODIGO = 77;
            _conversaRepositoryMock.Setup(r => r.BuscaPorTelefone(conversa.CON_TELEFONE)).ReturnsAsync(conversa);

            await Enviar(conversa.CON_TELEFONE, "oi");
            await Enviar(conversa.CON_TELEFONE, "alô?");

            _envioServiceMock.Verify(e => e.EnviarMensagem(conversa.CON_TELEFONE, MensagensBot.AindaEmAnalise), Times.Once);
        }

        [Fact]
        public async Task Recusado_Opcao1_VoltaParaCep_Opcao2_Atendente()
        {
            var conversa = NovaConversa(EtapaConversa.AguardandoAprovacao);
            conversa.CON_ULTIMA_MENSAGEM = BotService.MarcaRecusado;
            _conversaRepositoryMock.Setup(r => r.BuscaPorTelefone(conversa.CON_TELEFONE)).ReturnsAsync(conversa);

            await Enviar(conversa.CON_TELEFONE, "1");
            conversa.CON_ETAPA.Should().Be(EtapaConversa.AguardandoCep);
            conversa.CON_ULTIMA_MENSAGEM.Should().Be(BotService.MarcaRefazendo);

            var outra = NovaConversa(EtapaConversa.AguardandoAprovacao, "11888888888");
            outra.CON_ULTIMA_MENSAGEM = BotService.MarcaRecusado;
            _conversaRepositoryMock.Setup(r => r.BuscaPorTelefone(outra.CON_TELEFONE)).ReturnsAsync(outra);

            await Enviar(outra.CON_TELEFONE, "2");
            _envioServiceMock.Verify(e => e.EnviarMensagem(outra.CON_TELEFONE, MensagensBot.AtendenteVaiFalar), Times.Once);
            outra.CON_ETAPA.Should().Be(EtapaConversa.AguardandoAprovacao);
        }

        [Fact]
        public async Task Refazendo_FotoAtualizaClienteRecusado()
        {
            var conversa = ConversaAguardandoFoto();
            conversa.CON_CLICODIGO = 9;
            conversa.CON_ULTIMA_MENSAGEM = new EnderecoParcial { Cep = "98801000", Numero = "5", Refazendo = true }.ParaJson();
            _midiaServiceMock.Setup(m => m.BaixarAsync(UrlFoto, It.IsAny<CancellationToken>())).ReturnsAsync(new MidiaBaixada { Conteudo = new byte[] { 1 } });
            _clienteServiceMock.Setup(s => s.RefazerCadastroAsync(It.IsAny<Cliente>(), It.IsAny<FotoCliente>())).ReturnsAsync(true);

            await Enviar(conversa.CON_TELEFONE, "", Foto());

            _clienteServiceMock.Verify(s => s.RefazerCadastroAsync(It.Is<Cliente>(c => c.CLI_CODIGO == 9 && c.CLI_NUMERO == "5"), It.IsAny<FotoCliente>()), Times.Once);
            _clienteServiceMock.Verify(s => s.CreateClienteComFotoAsync(It.IsAny<Cliente>(), It.IsAny<FotoCliente>()), Times.Never);
            conversa.CON_ETAPA.Should().Be(EtapaConversa.AguardandoAprovacao);
        }

        private Conversa ConversaNoMenu()
        {
            var c = NovaConversa(EtapaConversa.MenuCliente);
            c.CON_CLICODIGO = 9;
            _conversaRepositoryMock.Setup(r => r.BuscaPorTelefone(c.CON_TELEFONE)).ReturnsAsync(c);
            return c;
        }

        [Fact]
        public async Task Menu1_EnviaLinkDoCatalogo()
        {
            var c = ConversaNoMenu();
            _integBlindMock.Setup(i => i.GerarLinkCatalogoAsync(9, null)).ReturnsAsync(new LinkCatalogo(SituacaoLink.Ok, "https://cat/c/x"));

            await Enviar(c.CON_TELEFONE, "1");

            _envioServiceMock.Verify(e => e.EnviarMensagem(c.CON_TELEFONE, MensagensBot.LinkCatalogo("https://cat/c/x")), Times.Once);
            c.CON_ETAPA.Should().Be(EtapaConversa.MenuCliente);
        }

        [Theory]
        [InlineData(SituacaoLink.ClienteSemAcesso)]
        [InlineData(SituacaoLink.Falha)]
        public async Task Menu1_SemLink(SituacaoLink situacao)
        {
            var c = ConversaNoMenu();
            _integBlindMock.Setup(i => i.GerarLinkCatalogoAsync(9, null)).ReturnsAsync(new LinkCatalogo(situacao, null));

            await Enviar(c.CON_TELEFONE, "1");

            var esperado = situacao == SituacaoLink.Falha ? MensagensBot.CatalogoFalha : MensagensBot.CatalogoIndisponivel;
            _envioServiceMock.Verify(e => e.EnviarMensagem(c.CON_TELEFONE, esperado), Times.Once);
        }

        [Fact]
        public async Task Menu2_ListaUltimosPedidos()
        {
            var c = ConversaNoMenu();
            var pedidos = new List<PedidoResumo> { new() { PED_CODIGO = 42, PED_DATA_PEDIDO = new DateTime(2026, 11, 9), PED_BLING_SITUACAO = "Em aberto" } };
            _pedidosCatalogoMock.Setup(p => p.UltimosAsync(9, 5)).ReturnsAsync(pedidos);

            await Enviar(c.CON_TELEFONE, "2");

            _envioServiceMock.Verify(e => e.EnviarMensagem(c.CON_TELEFONE, MensagensBot.MeusPedidos(pedidos)), Times.Once);
        }

        [Fact]
        public async Task Menu_OpcaoInvalida_EtapaNaoMuda()
        {
            var c = ConversaNoMenu();

            await Enviar(c.CON_TELEFONE, "9");

            c.CON_ETAPA.Should().Be(EtapaConversa.MenuCliente);
            _envioServiceMock.Verify(e => e.EnviarMensagem(c.CON_TELEFONE, MensagensBot.OpcaoInvalida), Times.Once);
        }

        private Conversa ConversaConfirmando()
        {
            var c = NovaConversa(EtapaConversa.AguardandoConfirmacaoPedido);
            c.CON_CLICODIGO = 9;
            c.CON_PEDCODIGO = 42;
            _conversaRepositoryMock.Setup(r => r.BuscaPorTelefone(c.CON_TELEFONE)).ReturnsAsync(c);
            return c;
        }

        [Fact]
        public async Task Confirmacao1_ConfirmaEVoltaAoMenu()
        {
            var c = ConversaConfirmando();
            _pedidosCatalogoMock.Setup(p => p.ConfirmarAsync(42, 9)).ReturnsAsync(true);

            await Enviar(c.CON_TELEFONE, "1");

            c.CON_ETAPA.Should().Be(EtapaConversa.MenuCliente);
            c.CON_PEDCODIGO.Should().BeNull();
            _envioServiceMock.Verify(e => e.EnviarMensagem(c.CON_TELEFONE, MensagensBot.PedidoConfirmado), Times.Once);
        }

        [Fact]
        public async Task Confirmacao1_PedidoExpirado()
        {
            var c = ConversaConfirmando();
            _pedidosCatalogoMock.Setup(p => p.ConfirmarAsync(42, 9)).ReturnsAsync(false);

            await Enviar(c.CON_TELEFONE, "1");

            c.CON_ETAPA.Should().Be(EtapaConversa.MenuCliente);
            _envioServiceMock.Verify(e => e.EnviarMensagem(c.CON_TELEFONE, MensagensBot.PedidoIndisponivel), Times.Once);
        }

        [Fact]
        public async Task Confirmacao2_EnviaLinkDeAlteracaoEFicaNaEtapa()
        {
            var c = ConversaConfirmando();
            _integBlindMock.Setup(i => i.GerarLinkCatalogoAsync(9, 42)).ReturnsAsync(new LinkCatalogo(SituacaoLink.Ok, "https://cat/c/y"));

            await Enviar(c.CON_TELEFONE, "2");

            c.CON_ETAPA.Should().Be(EtapaConversa.AguardandoConfirmacaoPedido);
            _envioServiceMock.Verify(e => e.EnviarMensagem(c.CON_TELEFONE, MensagensBot.LinkAlterar("https://cat/c/y")), Times.Once);
        }

        [Fact]
        public async Task Confirmacao3_Cancela()
        {
            var c = ConversaConfirmando();
            _pedidosCatalogoMock.Setup(p => p.CancelarAsync(42, 9)).ReturnsAsync(true);

            await Enviar(c.CON_TELEFONE, "3");

            c.CON_ETAPA.Should().Be(EtapaConversa.MenuCliente);
            _envioServiceMock.Verify(e => e.EnviarMensagem(c.CON_TELEFONE, MensagensBot.PedidoCancelado), Times.Once);
        }

        [Fact]
        public async Task Confirmacao_OpcaoInvalida_PermaneceNaEtapa()
        {
            var c = ConversaConfirmando();

            await Enviar(c.CON_TELEFONE, "talvez");

            c.CON_ETAPA.Should().Be(EtapaConversa.AguardandoConfirmacaoPedido);
            _envioServiceMock.Verify(e => e.EnviarMensagem(c.CON_TELEFONE, MensagensBot.OpcaoConfirmacaoInvalida), Times.Once);
        }

        [Theory]
        [InlineData(EtapaConversa.AguardandoAprovacao, MensagensBot.AindaEmAnalise)]
        [InlineData(EtapaConversa.AguardandoConfirmacaoPedido, MensagensBot.OpcaoConfirmacaoInvalida)]
        public async Task Reabrir_PreservaEtapasQueEsperamAlgo(EtapaConversa etapa, string mensagem)
        {
            var c = NovaConversa(etapa);
            c.CON_STATUS = StatusConversa.Finalizada;
            c.CON_CLICODIGO = 9;
            _conversaRepositoryMock.Setup(r => r.BuscaPorTelefone(c.CON_TELEFONE)).ReturnsAsync(c);

            await Enviar(c.CON_TELEFONE, "oi");

            c.CON_STATUS.Should().Be(StatusConversa.Ativa);
            c.CON_ETAPA.Should().Be(etapa);
            _envioServiceMock.Verify(e => e.EnviarMensagem(c.CON_TELEFONE, mensagem), Times.Once);
        }

        [Theory]
        [InlineData(EtapaConversa.AguardandoCep, "")]
        [InlineData(EtapaConversa.AguardandoNumero, "Rua A")]
        [InlineData(EtapaConversa.AguardandoNumero, "")]
        [InlineData(EtapaConversa.AguardandoFotoFachada, "Rua A")]
        public async Task Reabrir_RefazendoCadastro_MantemEtapaEReenviaPasso(EtapaConversa etapa, string logradouro)
        {
            var c = NovaConversa(etapa);
            c.CON_STATUS = StatusConversa.Finalizada;
            c.CON_CLICODIGO = 9;
            var end = new EnderecoParcial { Cep = "98801000", Logradouro = logradouro, Bairro = "Centro", Cidade = "X", Uf = "RS", Refazendo = true };
            c.CON_ULTIMA_MENSAGEM = end.ParaJson();
            _conversaRepositoryMock.Setup(r => r.BuscaPorTelefone(c.CON_TELEFONE)).ReturnsAsync(c);

            await Enviar(c.CON_TELEFONE, "oi");

            c.CON_STATUS.Should().Be(StatusConversa.Ativa);
            c.CON_ETAPA.Should().Be(etapa);
            var esperado = etapa switch
            {
                EtapaConversa.AguardandoCep => MensagensBot.PedirCep,
                EtapaConversa.AguardandoNumero => logradouro == "" ? MensagensBot.PedirRuaENumero(end) : MensagensBot.PedirNumero(end),
                _ => MensagensBot.PedirFotoFachada
            };
            _envioServiceMock.Verify(e => e.EnviarMensagem(c.CON_TELEFONE, esperado), Times.Once);
        }

        [Fact]
        public async Task Cep_SemLogradouro_PedeRuaENumeroEGuardaTextoComoLogradouro()
        {
            var conversa = NovaConversa(EtapaConversa.AguardandoCep);
            _conversaRepositoryMock.Setup(r => r.BuscaPorTelefone(conversa.CON_TELEFONE)).ReturnsAsync(conversa);
            _cepMock.Setup(c => c.ConsultarAsync("98800000")).ReturnsAsync(new ResultadoCep(SituacaoCep.Encontrado,
                new EnderecoParcial { Cep = "98800000", Cidade = "Santo Ângelo", Uf = "RS" }));

            await Enviar(conversa.CON_TELEFONE, "98800000");
            _envioServiceMock.Verify(e => e.EnviarMensagem(conversa.CON_TELEFONE,
                MensagensBot.PedirRuaENumero(new EnderecoParcial { Cidade = "Santo Ângelo", Uf = "RS" })), Times.Once);

            await Enviar(conversa.CON_TELEFONE, "Rua X 12");
            var end = EnderecoParcial.De(conversa.CON_ULTIMA_MENSAGEM);
            end.Logradouro.Should().Be("Rua X 12");
            end.Cidade.Should().Be("Santo Ângelo");
            end.Cep.Should().Be("98800000");
            conversa.CON_ETAPA.Should().Be(EtapaConversa.AguardandoFotoFachada);
        }

        [Fact]
        public async Task Refazendo_RefazerRetornaFalse_PendenteTrataComoSucesso()
        {
            var conversa = ConversaAguardandoFoto();
            conversa.CON_CLICODIGO = 9;
            conversa.CON_ULTIMA_MENSAGEM = new EnderecoParcial { Cep = "98801000", Refazendo = true }.ParaJson();
            _midiaServiceMock.Setup(m => m.BaixarAsync(UrlFoto, It.IsAny<CancellationToken>())).ReturnsAsync(new MidiaBaixada { Conteudo = new byte[] { 1 } });
            _clienteServiceMock.Setup(s => s.RefazerCadastroAsync(It.IsAny<Cliente>(), It.IsAny<FotoCliente>())).ReturnsAsync(false);
            _clienteServiceMock.Setup(s => s.BuscaPorCpf("12345678900")).ReturnsAsync(new Cliente { CLI_CODIGO = 9, CLI_STATUS_APROVACAO = StatusAprovacao.Pendente });

            await Enviar(conversa.CON_TELEFONE, "", Foto());

            conversa.CON_ETAPA.Should().Be(EtapaConversa.AguardandoAprovacao);
            _envioServiceMock.Verify(e => e.EnviarMensagem(conversa.CON_TELEFONE, MensagensBot.CadastroEmAnalise), Times.Once);
        }

        [Fact]
        public async Task Refazendo_RefazerRetornaFalse_AprovadoVaiParaMenu()
        {
            var conversa = ConversaAguardandoFoto();
            conversa.CON_CLICODIGO = 9;
            conversa.CON_ULTIMA_MENSAGEM = new EnderecoParcial { Cep = "98801000", Refazendo = true }.ParaJson();
            _midiaServiceMock.Setup(m => m.BaixarAsync(UrlFoto, It.IsAny<CancellationToken>())).ReturnsAsync(new MidiaBaixada { Conteudo = new byte[] { 1 } });
            _clienteServiceMock.Setup(s => s.RefazerCadastroAsync(It.IsAny<Cliente>(), It.IsAny<FotoCliente>())).ReturnsAsync(false);
            _clienteServiceMock.Setup(s => s.BuscaPorCpf("12345678900")).ReturnsAsync(new Cliente { CLI_CODIGO = 9, CLI_NOME = "F", CLI_STATUS_APROVACAO = StatusAprovacao.Aprovado });

            await Enviar(conversa.CON_TELEFONE, "", Foto());

            conversa.CON_ETAPA.Should().Be(EtapaConversa.MenuCliente);
            _envioServiceMock.Verify(e => e.EnviarMensagem(conversa.CON_TELEFONE, MensagensBot.ClienteEncontrado("F")), Times.Once);
        }

        [Fact]
        public async Task Refazendo_SemClicodigo_BuscaPorCpfEUsaCodigoExistente()
        {
            var conversa = ConversaAguardandoFoto();
            conversa.CON_CLICODIGO = null;
            conversa.CON_ULTIMA_MENSAGEM = new EnderecoParcial { Cep = "98801000", Refazendo = true }.ParaJson();
            _midiaServiceMock.Setup(m => m.BaixarAsync(UrlFoto, It.IsAny<CancellationToken>())).ReturnsAsync(new MidiaBaixada { Conteudo = new byte[] { 1 } });
            _clienteServiceMock.Setup(s => s.BuscaPorCpf("12345678900")).ReturnsAsync(new Cliente { CLI_CODIGO = 15, CLI_STATUS_APROVACAO = StatusAprovacao.Recusado });
            _clienteServiceMock.Setup(s => s.RefazerCadastroAsync(It.IsAny<Cliente>(), It.IsAny<FotoCliente>())).ReturnsAsync(true);

            await Enviar(conversa.CON_TELEFONE, "", Foto());

            _clienteServiceMock.Verify(s => s.RefazerCadastroAsync(It.Is<Cliente>(c => c.CLI_CODIGO == 15), It.IsAny<FotoCliente>()), Times.Once);
            _clienteServiceMock.Verify(s => s.CreateClienteComFotoAsync(It.IsAny<Cliente>(), It.IsAny<FotoCliente>()), Times.Never);
            conversa.CON_CLICODIGO.Should().Be(15);
            conversa.CON_ETAPA.Should().Be(EtapaConversa.AguardandoAprovacao);
        }

        [Fact]
        public async Task Refazendo_SemClicodigoENemClienteNoCpf_Cria()
        {
            var conversa = ConversaAguardandoFoto();
            conversa.CON_ULTIMA_MENSAGEM = new EnderecoParcial { Cep = "98801000", Refazendo = true }.ParaJson();
            _midiaServiceMock.Setup(m => m.BaixarAsync(UrlFoto, It.IsAny<CancellationToken>())).ReturnsAsync(new MidiaBaixada { Conteudo = new byte[] { 1 } });
            _clienteServiceMock.Setup(s => s.CreateClienteComFotoAsync(It.IsAny<Cliente>(), It.IsAny<FotoCliente>())).ReturnsAsync(30);

            await Enviar(conversa.CON_TELEFONE, "", Foto());

            conversa.CON_CLICODIGO.Should().Be(30);
            _clienteServiceMock.Verify(s => s.RefazerCadastroAsync(It.IsAny<Cliente>(), It.IsAny<FotoCliente>()), Times.Never);
        }

        [Fact]
        public async Task CpfPendente_AvisaUmaVezEOProximoOiFicaCalado()
        {
            var conversa = NovaConversa(EtapaConversa.AguardandoCpf);
            _conversaRepositoryMock.Setup(r => r.BuscaPorTelefone(conversa.CON_TELEFONE)).ReturnsAsync(conversa);
            _clienteServiceMock.Setup(s => s.BuscaPorCpf("12345678900")).ReturnsAsync(new Cliente { CLI_CODIGO = 1, CLI_CPFCNPJ = "12345678900" });

            await Enviar(conversa.CON_TELEFONE, "12345678900");
            await Enviar(conversa.CON_TELEFONE, "oi");

            _envioServiceMock.Verify(e => e.EnviarMensagem(conversa.CON_TELEFONE, MensagensBot.AindaEmAnalise), Times.Once);
        }

        [Fact]
        public async Task Recusado_OpcaoInvalida_ReenviaMotivo()
        {
            var conversa = NovaConversa(EtapaConversa.AguardandoAprovacao);
            conversa.CON_CPF = "12345678900";
            conversa.CON_ULTIMA_MENSAGEM = BotService.MarcaRecusado;
            _conversaRepositoryMock.Setup(r => r.BuscaPorTelefone(conversa.CON_TELEFONE)).ReturnsAsync(conversa);
            _clienteServiceMock.Setup(s => s.BuscaPorCpf("12345678900")).ReturnsAsync(new Cliente { CLI_MOTIVO_RECUSA = "CNPJ baixado" });

            await Enviar(conversa.CON_TELEFONE, "blz");

            _envioServiceMock.Verify(e => e.EnviarMensagem(conversa.CON_TELEFONE, MensagensBot.CadastroRecusado("CNPJ baixado")), Times.Once);
        }

        [Fact]
        public async Task Recusado_OpcaoInvalidaSemMotivo_UsaOpcaoRecusaInvalida()
        {
            var conversa = NovaConversa(EtapaConversa.AguardandoAprovacao);
            conversa.CON_ULTIMA_MENSAGEM = BotService.MarcaRecusado;
            _conversaRepositoryMock.Setup(r => r.BuscaPorTelefone(conversa.CON_TELEFONE)).ReturnsAsync(conversa);

            await Enviar(conversa.CON_TELEFONE, "blz");

            _envioServiceMock.Verify(e => e.EnviarMensagem(conversa.CON_TELEFONE, MensagensBot.OpcaoRecusaInvalida), Times.Once);
        }

        [Fact]
        public async Task Recusado_DepoisDoAtendente_BotFicaCalado()
        {
            var conversa = NovaConversa(EtapaConversa.AguardandoAprovacao);
            conversa.CON_ULTIMA_MENSAGEM = BotService.MarcaRecusado;
            _conversaRepositoryMock.Setup(r => r.BuscaPorTelefone(conversa.CON_TELEFONE)).ReturnsAsync(conversa);

            await Enviar(conversa.CON_TELEFONE, "2");
            await Enviar(conversa.CON_TELEFONE, "preciso de ajuda");
            _envioServiceMock.Verify(e => e.EnviarMensagem(conversa.CON_TELEFONE, It.IsAny<string>()), Times.Once);
            conversa.CON_ETAPA.Should().Be(EtapaConversa.AguardandoAprovacao);

            await Enviar(conversa.CON_TELEFONE, "1");

            conversa.CON_ETAPA.Should().Be(EtapaConversa.AguardandoCep);
            conversa.CON_ULTIMA_MENSAGEM.Should().Be(BotService.MarcaRefazendo);
            _envioServiceMock.Verify(e => e.EnviarMensagem(conversa.CON_TELEFONE, MensagensBot.PedirCep), Times.Once);
        }

        [Fact]
        public async Task Confirmacao_SemClicodigo_VoltaParaCpf()
        {
            var c = NovaConversa(EtapaConversa.AguardandoConfirmacaoPedido);
            c.CON_PEDCODIGO = 42;
            _conversaRepositoryMock.Setup(r => r.BuscaPorTelefone(c.CON_TELEFONE)).ReturnsAsync(c);

            await Enviar(c.CON_TELEFONE, "1");

            c.CON_ETAPA.Should().Be(EtapaConversa.AguardandoCpf);
            _envioServiceMock.Verify(e => e.EnviarMensagem(c.CON_TELEFONE, MensagensBot.ErroIdentificacaoCliente), Times.Once);
            _pedidosCatalogoMock.Verify(p => p.ConfirmarAsync(It.IsAny<int>(), It.IsAny<int>()), Times.Never);
        }

        [Fact]
        public async Task EtapaAntigaNovoPedido_CaiNoMenu()
        {
            var c = NovaConversa(EtapaConversa.NovoPedido);
            c.CON_CLICODIGO = 9;
            _conversaRepositoryMock.Setup(r => r.BuscaPorTelefone(c.CON_TELEFONE)).ReturnsAsync(c);

            await Enviar(c.CON_TELEFONE, "2x pizza");

            c.CON_ETAPA.Should().Be(EtapaConversa.MenuCliente);
            _envioServiceMock.Verify(e => e.EnviarMensagem(c.CON_TELEFONE, MensagensBot.OpcaoInvalida), Times.Once);
        }

        [Theory]
        [InlineData(5, "Bom dia")]
        [InlineData(11, "Bom dia")]
        [InlineData(12, "Boa tarde")]
        [InlineData(17, "Boa tarde")]
        [InlineData(18, "Boa noite")]
        [InlineData(0, "Boa noite")]
        [InlineData(4, "Boa noite")]
        public void Saudacao_DependeDaHora(int hora, string esperado)
        {
            MensagensBot.Saudacao(hora).Should().Be(esperado);
        }
    }
}
