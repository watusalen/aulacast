using AulaCast.Core;
using Xunit;

namespace AulaCast.Core.Tests;

/// Seções 1, 10, 13, 20, 21, 26-29 do TestRunnerMain, SalaDeEsperaTests, PermissaoDeTelaTests e a
/// parte de view model de PerfilChamada, Enquete e Recebimento.
// Na coleção "rede": um teste daqui troca o `Despachante`, que o `AppE2ETests` também troca.
[Collection("rede")]
public sealed class MainViewModelTests : IDisposable
{
    private readonly string pasta = Directory.CreateTempSubdirectory("aulacast-vm-").FullName;
    public void Dispose() { try { Directory.Delete(pasta, true); } catch { } }

    private sealed record Montagem(MainViewModel Vm, FakeCaptureService Captura, FakeServer Servidor,
        FakeSystemActivity Atividade, FakeHostname Nome, FakePermission Permissao, FakeH264 H264, FakeAdvertiser Anuncio);

    private Montagem Montar(bool permissao = true, bool capturaFalha = false)
    {
        var captura = new FakeCaptureService { FalhaAoIniciar = capturaFalha };
        var servidor = new FakeServer();
        var atividade = new FakeSystemActivity();
        var nome = new FakeHostname();
        var perm = new FakePermission(permissao);
        var h264 = new FakeH264();
        var anuncio = new FakeAdvertiser();
        var vm = new MainViewModel(captura, new FakeEncoder(), servidor, anuncio, atividade, perm, nome, h264)
        {
            PastaDasChamadas = Path.Combine(pasta, "chamadas"),
            PastaDasEnquetes = Path.Combine(pasta, "enquetes"),
            PastaDosRecebidos = Path.Combine(pasta, "recebidos"),
        };
        return new(vm, captura, servidor, atividade, nome, perm, h264, anuncio);
    }

    private static void Entrar(MainViewModel vm, string id, string ip, string? nome)
    {
        vm.DidClientConnect(new ConnectedClient("Conexão", ip, id));
        if (nome != null) vm.DidIdentifyStudent(id, nome);
    }

    private static async Task Esperar(Func<bool> condicao, int ms = 3000)
    {
        var fim = DateTime.UtcNow.AddMilliseconds(ms);
        while (!condicao() && DateTime.UtcNow < fim) await Task.Delay(10);
    }

    // MARK: Seção 1: caminho completo servidor -> view model -> gerenciador

    [Fact]
    public void IdDoHandshakeENomeChegamAoGerenciador()
    {
        var m = Montar();
        var aluno = new ConnectedClient("Aluno-2.55", "192.168.2.55");
        m.Vm.DidClientConnect(aluno);
        Assert.Equal(aluno.Id, m.Vm.ClientManager.Clients[0].Id);
        m.Vm.DidIdentifyStudent(aluno.Id, "Ana Beatriz");
        Assert.Equal("Ana Beatriz", m.Vm.ClientManager.IdentifiedClients[0].Name);
        Assert.Single(m.Vm.ClientManager.Clients);
        Assert.Same(m.Vm, m.Servidor.HandRaiseObserver);
    }

    // MARK: Seção 10: prévia e pausa

    [Fact]
    public async Task PreviaAtualizaCongelaNaPausaESomeAoParar()
    {
        var m = Montar();
        var jpeg = new byte[] { 0xFF, 0xD8, 0xFF, 0xD9 };
        Assert.Null(m.Vm.LatestPreviewImage);
        m.Vm.DidReceiveEncodedFrame(jpeg, true);
        Assert.Same(jpeg, m.Vm.LatestPreviewImage);

        m.Vm.TogglePause();
        var quadros = m.Servidor.QuadrosEnviados;
        m.Vm.DidReceiveEncodedFrame(new byte[] { 1 }, true);
        Assert.Equal(quadros, m.Servidor.QuadrosEnviados);
        Assert.Same(jpeg, m.Vm.LatestPreviewImage);

        // Em pausa nenhum codificador recebe quadro; o segmento de inicialização passa.
        m.Vm.DidReceiveFrame(new QuadroDeTela(10, 10, TimeSpan.Zero));
        Assert.Equal(0, m.H264.Codificados);
        m.Vm.DidReceiveFragment(new byte[] { 1 }, false, true);
        m.Vm.DidReceiveFragment(new byte[] { 2 }, true, false);
        Assert.Single(m.Servidor.Fragmentos);
        Assert.True(m.Servidor.Fragmentos[0].Init);
        m.Vm.TogglePause();
        m.Vm.DidReceiveFrame(new QuadroDeTela(10, 10, TimeSpan.Zero));
        Assert.Equal(1, m.H264.Codificados);
        Assert.True(m.H264.QuadrosChavePedidos >= 1);

        await m.Vm.StopStream();
        Assert.Null(m.Vm.LatestPreviewImage);
    }

    [Fact]
    public void PreviaFicaEmDoisQuadrosPorSegundo()
    {
        var estado = new StreamRuntimeState();
        var t = new DateTime(2026, 1, 1);
        estado.Agora = () => t;
        Assert.True(estado.ShouldUpdatePreview());
        t = t.AddMilliseconds(400);
        Assert.False(estado.ShouldUpdatePreview());
        t = t.AddMilliseconds(200);
        Assert.True(estado.ShouldUpdatePreview());
    }

    // MARK: Seção 13: proteção contra o sono

    [Fact]
    public async Task ProtecaoContraOSonoSeguraNaQuedaESoltaAoParar()
    {
        var m = Montar();
        Assert.False(m.Atividade.IsHoldingActivity);
        await m.Vm.StartStream();
        Assert.True(m.Atividade.IsHoldingActivity);
        Assert.Equal(1, m.Atividade.Inicios);
        Assert.True(m.Vm.IsSessionOpen);
        Assert.False(string.IsNullOrEmpty(m.Atividade.UltimaRazao));

        m.Vm.CaptureDidStopUnexpectedly("O monitor foi desconectado.");
        Assert.True(m.Servidor.IsRunning);
        Assert.True(m.Atividade.IsHoldingActivity);
        Assert.True(m.Vm.IsSessionOpen && !m.Vm.IsStreaming);
        Assert.Equal("O monitor foi desconectado.", m.Vm.StreamErrorMessage);
        Assert.Contains(m.Servidor.ControlMessages, c => c.Type == "STREAM_ENDED" && c.Payload!["reason"] == "O monitor foi desconectado.");
        Assert.Contains(m.Servidor.EventosDeSessao, e => e.Tipo == "captura" && (string?)e.Dados["motivo"] == "erro do sistema");

        // Cair e voltar não acumula: um único "Parar" libera.
        await m.Vm.StartStream();
        Assert.True(m.Vm.IsStreaming);
        await m.Vm.StopStream();
        Assert.False(m.Atividade.IsHoldingActivity);
        Assert.False(m.Vm.IsSessionOpen);
    }

    // MARK: Seção 20: duplo clique e servidor que cai

    [Fact]
    public async Task DuploCliqueNaoCriaSegundaCaptura()
    {
        var m = Montar();
        m.Captura.AtrasoAoIniciarMs = 200;
        var primeiro = m.Vm.StartStream();
        var segundo = m.Vm.StartStream();
        Assert.True(m.Vm.IsStarting);
        await Task.WhenAll(primeiro, segundo);
        Assert.Equal(1, m.Captura.Inicios);
        Assert.False(m.Vm.IsStarting);
    }

    [Fact]
    public async Task ServidorQueCaiTiraDoAoVivo()
    {
        var m = Montar();
        m.Vm.EsperasParaReabrirSala = new[] { 60.0 };
        await m.Vm.StartStream();
        m.Servidor.SimularFalha("A porta 8080 já está em uso por outro aplicativo.");
        await Esperar(() => !m.Atividade.IsHoldingActivity);
        Assert.False(m.Vm.IsStreaming);
        Assert.Contains("em uso", m.Vm.StreamErrorMessage);
        Assert.False(m.Atividade.IsHoldingActivity);
        m.Vm.FecharSala();
    }

    // MARK: Seção 21: a janela transmitida some

    [Fact]
    public async Task JanelaQueSomePausaEVoltaRetoma()
    {
        var m = Montar();
        await m.Vm.StartStream();
        m.Vm.CaptureSourceDidDisappear("Visual Studio Code");
        Assert.True(m.Vm.IsPaused);
        Assert.True(m.Vm.IsStreaming);
        Assert.Equal("STREAM_PAUSED", m.Servidor.ControlMessages[^1].Type);
        Assert.Equal("A janela “Visual Studio Code” foi fechada ou minimizada, e a transmissão foi pausada. Reabra a janela ou escolha outra fonte para continuar.",
            m.Vm.StreamErrorMessage);
        Assert.Contains(m.Servidor.EventosDeSessao, e => e.Tipo == "pausa" && (string?)e.Dados["origem"] == "janela");

        m.Vm.CaptureSourceIsAvailableAgain();
        Assert.False(m.Vm.IsPaused);
        Assert.Equal("STREAM_RESUMED", m.Servidor.ControlMessages[^1].Type);
        Assert.Null(m.Vm.StreamErrorMessage);

        m.Vm.TogglePause();
        m.Vm.CaptureSourceIsAvailableAgain();
        Assert.True(m.Vm.IsPaused);
        m.Vm.CaptureSourceDidDisappear("Safari");
        m.Vm.CaptureSourceIsAvailableAgain();
        Assert.True(m.Vm.IsPaused);
        Assert.Contains(m.Servidor.EventosDeSessao, e => e.Tipo == "pausa" && (string?)e.Dados["origem"] == "professor");
    }

    // MARK: Seções 23 e 25: arquivos compartilhados

    [Fact]
    public void CompartilharPulaPastasERepeticoesEAvisa()
    {
        var m = Montar();
        var arquivos = Directory.CreateDirectory(Path.Combine(pasta, "material")).FullName;
        var apostila = Path.Combine(arquivos, "Apostila de Lo\u0301gica.pdf");
        File.WriteAllText(apostila, "conteúdo");
        var zip = Path.Combine(arquivos, "projeto.zip");
        File.WriteAllBytes(zip, new byte[1000]);
        m.Vm.ShareFiles(new[] { apostila, zip, arquivos, apostila });
        Assert.Equal(2, m.Vm.SharedFiles.Count);
        Assert.Equal("Apostila de Lógica.pdf", m.Vm.SharedFiles[0].Name);
        Assert.Equal("Não foi possível compartilhar: material. Pastas precisam ser compactadas antes.", m.Vm.SharedFilesNotice);
        Assert.Equal(2, m.Servidor.ArquivosCompartilhados.Count);
        Assert.Equal(new FileInfo(apostila).Length, m.Vm.SharedFiles[0].Size);

        var id = m.Vm.SharedFiles[0].Id;
        m.Servidor.OnFileDownloadUpdate!(new FileDownloadStats(id, 1, 2));
        Assert.Equal(2, m.Vm.FileDownloadStatsPorArquivo[id].Concluidos);
        m.Vm.RemoveSharedFile(id);
        m.Servidor.OnFileDownloadUpdate!(new FileDownloadStats(id, 0, 3));
        Assert.False(m.Vm.FileDownloadStatsPorArquivo.ContainsKey(id));
        Assert.Single(m.Servidor.ArquivosCompartilhados);
    }

    // MARK: Seção 26: endereço para a turma

    [Fact]
    public async Task EnderecoMostraIpAteONomeConfirmar()
    {
        var m = Montar();
        Assert.Equal("192.168.1.10:8080", m.Vm.DisplayAddress);
        Assert.Equal("http://192.168.1.10:8080", m.Vm.ServerURLString);

        var s80 = new FakeServer { Port = 80 };
        var vm80 = new MainViewModel(new FakeCaptureService(), new FakeEncoder(), s80);
        Assert.Equal("192.168.1.10", vm80.DisplayAddress);
        Assert.Equal("http://192.168.1.10", vm80.ServerURLString);

        await m.Vm.StartStream();
        Assert.True(m.Vm.IsSessionOpen);
        Assert.Equal("192.168.1.10", m.Nome.Ip);
        Assert.Equal("192.168.1.10:8080", m.Vm.DisplayAddress);
        m.Nome.Confirmar("aulacast-2.local");
        Assert.Equal("aulacast-2.local:8080", m.Vm.DisplayAddress);
        m.Nome.Confirmar(null);
        Assert.Equal("192.168.1.10:8080", m.Vm.DisplayAddress);
        m.Nome.Confirmar("aulacast.local");
        Assert.Equal("aulacast.local:8080", m.Vm.DisplayAddress);
        Assert.Equal(new[] { "confirmado", "perdido", "confirmado" },
            m.Servidor.EventosDeSessao.Where(e => e.Tipo == "mdns").Select(e => (string?)e.Dados["estado"]));

        m.Servidor.LocalIPAddress = "10.0.0.7";
        m.Vm.UpdateServerURL();
        Assert.Equal("10.0.0.7:8080", m.Vm.DisplayAddress);
        Assert.Equal("10.0.0.7", m.Nome.Ip);
        Assert.Contains(m.Servidor.EventosDeSessao, e => e.Tipo == "rede" && (string?)e.Dados["de"] == "192.168.1.10" && (string?)e.Dados["para"] == "10.0.0.7");
    }

    // MARK: Seções 27-29: chat, mão levantada, fixada

    [Fact]
    public void ContadorDeNaoLidasContaSoParticipantes()
    {
        var m = Montar();
        m.Vm.DidReceiveChatMessage(new ChatMessage("Ana", "oi"));
        m.Vm.DidReceiveChatMessage(new ChatMessage("Carlos", "dúvida"));
        m.Vm.SendProfMessage("respondendo");
        Assert.Equal(2, m.Vm.StudentMessagesReceived);
        for (var i = 0; i < ChatManagerService.MaxMessages + 5; i++) m.Vm.DidReceiveChatMessage(new ChatMessage("Ana", $"m{i}"));
        Assert.Equal(ChatManagerService.MaxMessages + 7, m.Vm.StudentMessagesReceived);
    }

    [Fact]
    public void ChatLigadoEVisivelAvisamATurma()
    {
        var m = Montar();
        m.Vm.IsChatEnabled = false;
        Assert.False(m.Servidor.IsChatEnabled);
        Assert.Equal(("CHAT_STATE", "false"), (m.Servidor.ControlMessages[^1].Type, m.Servidor.ControlMessages[^1].Payload!["enabled"]));
        m.Vm.IsStudentChatVisibleToClass = true;
        Assert.True(m.Servidor.IsStudentChatVisibleToClass);
        Assert.Equal(("CHAT_VISIBILITY", "true"), (m.Servidor.ControlMessages[^1].Type, m.Servidor.ControlMessages[^1].Payload!["visible"]));
        var chat = m.Servidor.EventosDeSessao.Where(e => e.Tipo == "chat").ToList();
        Assert.Equal(2, chat.Count);
        Assert.Equal(false, chat[1].Dados["ligado"]);
        Assert.Equal(true, chat[1].Dados["alunosVeemUnsAosOutros"]);
    }

    [Fact]
    public void MaoLevantadaPeloCaminhoCompleto()
    {
        var m = Montar();
        var elisa = new ConnectedClient("Aluno-0.40", "192.168.0.40");
        m.Vm.DidClientConnect(elisa);
        m.Vm.DidIdentifyStudent(elisa.Id, "Elisa");
        m.Vm.DidToggleHandRaise(elisa.Id, "Elisa", true);
        Assert.Equal(1, m.Vm.ClientManager.HandRaisedCount);
        Assert.True(m.Vm.ClientManager.Clients[0].IsHandRaised);
        m.Vm.LowerHand(elisa.Id);
        Assert.Equal(0, m.Vm.ClientManager.HandRaisedCount);
        Assert.Equal(new[] { elisa.Id }, m.Servidor.MaosAbaixadas);
        m.Vm.LowerHand(elisa.Id);
        Assert.Single(m.Servidor.MaosAbaixadas);
        m.Vm.DidToggleHandRaise(elisa.Id, "Elisa", true);
        m.Vm.DidToggleHandRaise(elisa.Id, "Elisa", false);
        Assert.Equal(0, m.Vm.ClientManager.HandRaisedCount);
        Assert.Single(m.Servidor.MaosAbaixadas);
    }

    [Fact]
    public void FixarEDesafixar()
    {
        var m = Montar();
        m.Vm.SendProfMessage("Leiam o capítulo 3");
        m.Vm.SendProfMessage("Portal: https://portal.exemplo.edu.br");
        var primeira = m.Vm.ChatManager.Messages[0];
        var segunda = m.Vm.ChatManager.Messages[1];
        m.Vm.PinMessage(primeira);
        Assert.Equal(primeira.Id, m.Vm.ChatManager.PinnedMessage!.Id);
        Assert.Equal(new[] { "Leiam o capítulo 3" }, m.Servidor.Fixacoes);
        m.Vm.PinMessage(segunda);
        m.Vm.PinMessage(segunda);
        Assert.Equal(2, m.Servidor.Fixacoes.Count);
        m.Vm.DidReceiveChatMessage(new ChatMessage("Hugo", "fixa a minha"));
        m.Vm.PinMessage(m.Vm.ChatManager.Messages[^1]);
        Assert.Equal(segunda.Id, m.Vm.ChatManager.PinnedMessage!.Id);
        Assert.Equal(2, m.Servidor.Fixacoes.Count);
        m.Vm.UnpinMessage();
        Assert.Null(m.Vm.ChatManager.PinnedMessage);
        Assert.Null(m.Servidor.Fixacoes[^1]);
        m.Vm.UnpinMessage();
        Assert.Equal(3, m.Servidor.Fixacoes.Count);
    }

    // MARK: Sala de espera (ADR-010)

    [Fact]
    public async Task SalaAbreUmaVezETransmitirNaoSobeOServidorDeNovo()
    {
        var m = Montar();
        Assert.False(m.Vm.IsRoomOpen || m.Servidor.IsRunning);
        m.Vm.AbrirSala();
        m.Vm.AbrirSala();
        Assert.True(m.Vm.IsRoomOpen && m.Servidor.IsRunning && m.Servidor.Inicios == 1);
        Assert.True(m.Anuncio.IsAdvertising);
        Assert.False(m.Vm.IsStreaming || m.Vm.IsSessionOpen);
        Assert.NotNull(m.Servidor.Recebimento);

        await m.Vm.StartStream();
        Assert.True(m.Vm.IsStreaming && m.Captura.IsRecording && m.Servidor.Inicios == 1);
        Assert.Equal("STREAM_STARTED", m.Servidor.ControlMessages[^1].Type);
        Assert.Null(m.Servidor.ControlMessages[^1].Payload);

        await m.Vm.StopStream();
        Assert.True(!m.Vm.IsStreaming && !m.Vm.IsSessionOpen && m.Vm.IsRoomOpen);
        Assert.True(m.Servidor.IsRunning && m.Servidor.Paradas == 0 && m.Servidor.TransmissoesEncerradas == 1);
        Assert.Contains(m.Servidor.ControlMessages, c => c.Type == "STREAM_ENDED" && c.Payload!["reason"] == "");

        await m.Vm.StartStream();
        Assert.True(m.Vm.IsStreaming && m.Servidor.Inicios == 1);
        await m.Vm.StopStream();
    }

    [Fact]
    public async Task PortaOcupadaDaRecadoEIniciarTentaDeNovo()
    {
        var m = Montar();
        m.Vm.EsperasParaReabrirSala = new[] { 60.0 };
        m.Servidor.FalhaAoIniciar = true;
        m.Vm.AbrirSala();
        Assert.False(m.Vm.IsRoomOpen);
        Assert.Equal("Outro aplicativo está usando a conexão necessária (porta 8080). Feche-o: o AulaCast tenta de novo sozinho", m.Vm.StreamErrorMessage);
        await m.Vm.StartStream();
        Assert.False(m.Vm.IsStreaming);
        Assert.NotNull(m.Vm.StreamErrorMessage);
        Assert.False(m.Captura.IsRecording);
        m.Servidor.FalhaAoIniciar = false;
        await m.Vm.StartStream();
        Assert.True(m.Vm.IsRoomOpen && m.Vm.IsStreaming);
        m.Servidor.SimularFalha("queda");
        await Esperar(() => !m.Vm.IsSessionOpen);
        Assert.True(!m.Vm.IsRoomOpen && !m.Vm.IsStreaming && m.Vm.StreamErrorMessage == "queda");
        Assert.DoesNotContain(m.Servidor.ControlMessages, c => c.Type == "STREAM_ENDED");
        m.Vm.FecharSala();
    }

    /// Com a fila da tela de verdade (como o DispatcherQueue do app), a reabertura para quando a sala
    /// abre e não tenta mais nada (a tentativa é esperada antes de ler se abriu).
    [Fact]
    public async Task ReaberturaComFilaDeTelaParaQuandoAbre()
    {
        var fila = new System.Collections.Concurrent.BlockingCollection<Action>();
        var bomba = new Thread(() => { foreach (var a in fila.GetConsumingEnumerable()) a(); }) { IsBackground = true };
        bomba.Start();
        var anterior = Despachante.NaTela;
        var postados = 0;
        Despachante.NaTela = a => { Interlocked.Increment(ref postados); fila.Add(a); };
        try
        {
            var m = await NaFila(fila, () => Montar());
            m.Vm.EsperasParaReabrirSala = new[] { 0.05 };
            m.Servidor.FalhaAoIniciar = true;
            await NaFila(fila, () => { m.Vm.AbrirSala(); return 0; });
            m.Servidor.FalhaAoIniciar = false;
            await Esperar(() => m.Vm.IsRoomOpen);
            await Task.Delay(150);   // a tentativa que abriu termina e o laço sai
            var inicios = m.Servidor.Inicios;
            var antes = Volatile.Read(ref postados);
            await Task.Delay(300);
            Assert.Equal(inicios, m.Servidor.Inicios);
            Assert.Equal(antes, Volatile.Read(ref postados));   // ninguém mais tenta
        }
        finally
        {
            Despachante.NaTela = anterior;
            fila.CompleteAdding();
        }
    }

    private static Task<T> NaFila<T>(System.Collections.Concurrent.BlockingCollection<Action> fila, Func<T> f)
    {
        var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        fila.Add(() => { try { tcs.SetResult(f()); } catch (Exception e) { tcs.SetException(e); } });
        return tcs.Task;
    }

    [Fact]
    public async Task SalaReabreSozinhaQuandoAPortaLibera()
    {
        var m = Montar();
        m.Vm.EsperasParaReabrirSala = new[] { 0.05, 0.05 };
        m.Servidor.FalhaAoIniciar = true;
        m.Vm.AbrirSala();
        Assert.Contains("tenta de novo sozinho", m.Vm.StreamErrorMessage);
        Assert.False(m.Vm.StreamErrorMessage!.EndsWith('.'));
        await Task.Delay(200);
        Assert.False(m.Vm.IsRoomOpen);
        m.Servidor.FalhaAoIniciar = false;
        await Esperar(() => m.Vm.IsRoomOpen);
        Assert.True(m.Vm.IsRoomOpen && m.Servidor.IsRunning);
        Assert.Null(m.Vm.StreamErrorMessage);
        var inicios = m.Servidor.Inicios;
        await Task.Delay(200);
        Assert.Equal(inicios, m.Servidor.Inicios);
    }

    [Fact]
    public async Task QuedaNaEsperaReabreEFecharDePropositoCancela()
    {
        var m = Montar();
        m.Vm.AbrirSala();
        m.Vm.EsperasParaReabrirSala = new[] { 0.15 };
        m.Servidor.SimularFalha("queda na espera");
        Assert.True(!m.Vm.IsRoomOpen && m.Vm.StreamErrorMessage == "queda na espera");
        await Esperar(() => m.Vm.IsRoomOpen);
        Assert.True(m.Vm.IsRoomOpen && m.Servidor.Inicios == 2 && m.Vm.StreamErrorMessage == null);

        m.Servidor.FalhaAoIniciar = true;
        m.Servidor.SimularFalha("queda 2");
        await Task.Delay(50);
        m.Vm.FecharSala();
        m.Servidor.FalhaAoIniciar = false;
        await Task.Delay(400);
        Assert.False(m.Vm.IsRoomOpen);
    }

    [Fact]
    public async Task QuemEsperavaContinuaNaListaEOTempoSoCorreNaTransmissao()
    {
        var m = Montar();
        m.Vm.AbrirSala();
        Entrar(m.Vm, "c1", "10.0.0.7", "Ana");
        Assert.Single(m.Vm.ClientManager.IdentifiedClients);
        Assert.Equal("Ana", m.Vm.Ledger.Todos()[0].Nome);
        Assert.Equal(0, m.Vm.Ledger.Todos()[0].NaAula);
        await m.Vm.StartStream();
        Assert.Equal(1, m.Vm.ClientManager.TotalIdentificadosNaAula);
        Assert.Single(m.Vm.Ledger.Todos());
        await m.Vm.StopStream();
    }

    [Fact]
    public async Task SemTransmissaoNaoHaListaDePresenca()
    {
        var m = Montar();
        m.Vm.AbrirSala();
        Entrar(m.Vm, "c1", "10.0.0.7", "Ana");
        await m.Vm.StopStream();
        Assert.Null(m.Vm.AvisoDaChamada);
    }

    [Fact]
    public async Task CadaTransmissaoTemSuaListaEOLedgerZeraAntesDeReabrirAsMetricas()
    {
        var m = Montar();
        m.Vm.AbrirSala();
        Entrar(m.Vm, "c1", "10.0.0.7", "Ana");
        Entrar(m.Vm, "c2", "10.0.0.8", "Bia");
        var tempoNaReabertura = new List<double?>();
        m.Servidor.AoReabrirMetricas = () => tempoNaReabertura.Add(m.Vm.Ledger.Todos().FirstOrDefault(r => r.Nome == "Ana")?.NaAula);
        await m.Vm.StartStream();
        Assert.Equal(2, m.Vm.ClientManager.TotalIdentificadosNaAula);
        await Task.Delay(150);
        await m.Vm.StopStream();
        var tempoDaPrimeira = m.Vm.Ledger.Todos().First(r => r.Nome == "Ana").NaAula;
        Assert.True(tempoDaPrimeira > 0.1);
        Assert.Equal("Lista dos participantes salva", m.Vm.AvisoDaChamada?.Texto);

        m.Vm.DidClientDisconnect("c2");
        var antes = DateTime.Now;
        await m.Vm.StartStream();
        Assert.Equal(1, m.Vm.ClientManager.TotalIdentificadosNaAula);
        var ana = m.Vm.Ledger.Todos().First(r => r.Nome == "Ana");
        Assert.True(ana.EntrouAs >= antes.AddMilliseconds(-1));
        Assert.True(ana.Conexoes[0].EntrouAs < antes);
        Assert.True(ana.NaAula < 0.9);
        Assert.Equal(2, tempoNaReabertura.Count);
        Assert.Equal(0, tempoNaReabertura[1]);
        await m.Vm.StopStream();
        Assert.Equal(2, Directory.GetFiles(m.Vm.PastaDasChamadas, "*.csv").Length);
    }

    [Fact]
    public void ParametrosDoCodificadorIguaisAoMac()
    {
        var a = ParametrosDoCodificador.ParametrosDeTaxa(1920, 1080, 15);
        var b = ParametrosDoCodificador.ParametrosDeTaxa(1920, 1080, 30);
        Assert.Equal(1_244_160, a.TaxaMediaBps);
        Assert.Equal(2_488_320, b.TaxaMediaBps);
        Assert.Equal((int)(a.TaxaMediaBps * 1.5 / 8), a.TetoEmBytes);
        Assert.Equal(30, a.IntervaloChaveQuadros);
        Assert.Equal(60, b.IntervaloChaveQuadros);
        var zero = ParametrosDoCodificador.ParametrosDeTaxa(640, 360, 0);
        Assert.Equal(2, zero.IntervaloChaveQuadros);
        Assert.Equal(1_200_000, zero.TaxaMediaBps);
    }

    // MARK: Métricas da sessão: configuração e mudanças

    [Fact]
    public async Task ConfiguracaoDaCapturaVaiParaOArquivoDeMetricas()
    {
        var m = Montar();
        m.Captura.FrameRate = 15;
        m.Vm.AbrirSala();
        Assert.Equal("1080p", m.Servidor.ContextoDasMetricas!["resolucao"]);
        Assert.Equal(15, m.Servidor.ContextoDasMetricas["fps"]);
        Assert.Equal(1.24416, (double)m.Servidor.ContextoDasMetricas["taxaAlvoMbps"]!, 5);
        Assert.Equal("monitor", m.Servidor.ContextoDasMetricas["fonte"]);
        Assert.Equal(15, m.H264.FramesPerSecond);

        await m.Vm.StartStream();
        m.H264.Aplicado = (30, 2_488_320);
        m.Captura.FrameRate = 30;
        var config = m.Servidor.EventosDeSessao.Last(e => e.Tipo == "config").Dados;
        Assert.Equal(15, config["fpsDe"]);
        Assert.Equal(30, config["fpsPara"]);
        Assert.Equal(2_488_320, config["taxaAlvoBpsAplicada"]);
        Assert.Equal(true, config["encoderAtualizado"]);
        Assert.False(config.ContainsKey("resolucaoDe"));
        Assert.Equal(2_488_320, m.Servidor.ProvedorDeConfiguracao!().TaxaAlvoBps);

        m.Captura.OcultarApp(@"C:\Apps\chat.exe", "Chat");
        Assert.Equal(1, m.Servidor.EventosDeSessao.Last().Dados["ocultos"]);
        Assert.Equal("apps", m.Servidor.EventosDeSessao.Last().Tipo);
        await m.Vm.StopStream();
    }

    // MARK: Permissão de tela

    [Fact]
    public async Task PermissaoNegadaPedeUmaVezEDepoisMandaReabrir()
    {
        var m = Montar(permissao: false);
        await m.Vm.StartStream();
        Assert.True(m.Vm.NeedsScreenRecordingPermission);
        Assert.False(m.Captura.IsRecording);
        Assert.Equal(PermissaoDeTela.MensagemNegada, m.Vm.StreamErrorMessage);
        Assert.Equal(1, m.Permissao.PedidosFeitos);
        await m.Vm.StartStream();
        Assert.Equal("Já autorizou? Reabra o app para aplicar.", m.Vm.StreamErrorMessage);
        Assert.Equal(1, m.Permissao.PedidosFeitos);

        Assert.False(await m.Vm.ReverificarPermissao());
        Assert.True(m.Vm.NeedsScreenRecordingPermission);
        m.Permissao.ProbeOk = true;
        Assert.True(await m.Vm.ReverificarPermissao());
        Assert.False(m.Vm.NeedsScreenRecordingPermission);
        Assert.Null(m.Vm.StreamErrorMessage);

        m.Vm.AvisarFalhaAoReabrir();
        Assert.Equal(PermissaoDeTela.MensagemFalhaAoReabrir, m.Vm.StreamErrorMessage);
    }

    [Fact]
    public async Task ProbeVerdadeiroLiberaECapturaQueFalhaDaRecado()
    {
        var m = Montar(permissao: false);
        m.Permissao.ProbeOk = true;
        await m.Vm.StartStream();
        Assert.False(m.Vm.NeedsScreenRecordingPermission);
        Assert.True(m.Captura.IsRecording);

        var f = Montar(capturaFalha: true);
        await f.Vm.StartStream();
        Assert.False(f.Vm.IsStreaming);
        Assert.Equal("Falha ao iniciar captura: permissão negada.", f.Vm.StreamErrorMessage);
        f.Captura.FalhaAoIniciar = false;
        f.Captura.ErrorMessage = null;
    }

    // MARK: Perfil e aviso da lista de presença

    [Fact]
    public void PerfilPorNomeEAvisoDaChamada()
    {
        var m = Montar();
        m.Vm.Ledger.Connected("v1", "10.1.1.1");
        m.Vm.Ledger.Identified("v1", "Caio");
        m.Vm.Ledger.Identified("v1", "Caio Souza");
        m.Vm.AbrirPerfilPorNome("Zé Ninguém");
        Assert.Null(m.Vm.AlunoAberto);
        m.Vm.AbrirPerfilPorNome("caio");
        var idCaio = m.Vm.Ledger.PessoaId("v1");
        Assert.NotNull(idCaio);
        Assert.Equal(idCaio, m.Vm.AlunoAberto);
        m.Vm.DidClientDisconnect("v1");
        Assert.Equal(idCaio, m.Vm.AlunoAberto);
        Assert.NotNull(m.Vm.Ledger.ResumoDaPessoa(idCaio!));
        m.Vm.AlunoAberto = null;
        m.Vm.AbrirPerfil("v1");
        Assert.Null(m.Vm.AlunoAberto);

        var r = m.Vm.SalvarChamada();
        Assert.IsType<ResultadoDaChamada.Salva>(r);
        Assert.Equal("Lista dos participantes salva", m.Vm.AvisoDaChamada?.Texto);
        Assert.NotNull(m.Vm.AvisoDaChamada?.Arquivo);
        m.Vm.AvisoDaChamada = null;
        Assert.IsType<ResultadoDaChamada.Vazia>(m.Vm.SalvarChamada());
        Assert.Null(m.Vm.AvisoDaChamada);

        var ruim = Montar();
        var comum = Path.Combine(pasta, "arquivo.txt");
        File.WriteAllText(comum, "x");
        ruim.Vm.PastaDasChamadas = Path.Combine(comum, "sub");
        ruim.Vm.Ledger.Connected("w", "1.2.3.4");
        ruim.Vm.Ledger.Identified("w", "Dani");
        ruim.Vm.SalvarChamada();
        Assert.Equal("Não foi possível salvar a lista dos participantes. Verifique o espaço em disco.", ruim.Vm.AvisoDaChamada?.Texto);
        Assert.Null(ruim.Vm.AvisoDaChamada?.Arquivo);
    }

    // MARK: Enquete no view model (ADR-011)

    private static readonly string[] Ops = { "Sim", "Não", "Talvez" };

    [Fact]
    public void EnqueteIdentidadePrivacidadeEReconexao()
    {
        var m = Montar();
        var agendados = new List<Action>();
        m.Vm.EspacadorDeResultados.Agendar = (_, f) => agendados.Add(f);
        m.Vm.AbrirSala();
        Assert.Empty(m.Servidor.RetratoDasEnquetes!);
        Entrar(m.Vm, "a1", "10.0.0.1", "Ana");
        Entrar(m.Vm, "a2", "10.0.0.1", "Ana");
        Entrar(m.Vm, "b1", "10.0.0.2", "Bia");
        Entrar(m.Vm, "x1", "10.0.0.3", null);
        Assert.Null(m.Vm.AbrirEnquete("Qual?", Ops, false, false));
        var id = m.Vm.Enquetes.Atual!.Id;
        Assert.Equal(("POLL_OPENED", (string?)null), (m.Servidor.MensagensDeEnquete[^1].Type, m.Servidor.MensagensDeEnquete[^1].ClientId));
        Assert.Equal(id, m.Servidor.RetratoDasEnquetes![0]["id"]);
        m.Servidor.MensagensDeEnquete.Clear();

        m.Vm.DidReceivePollVote("x1", id, new[] { "o0" });
        Assert.Equal(0, m.Vm.Enquetes.Atual!.Votantes);

        m.Vm.DidReceivePollVote("a1", id, new[] { "o0" });
        var resultados = m.Servidor.MensagensDeEnquete.Where(x => x.Type == "POLL_RESULT").ToList();
        Assert.Equal(new HashSet<string?> { "a1", "a2" }, resultados.Select(x => x.ClientId).ToHashSet());
        Assert.All(resultados, x => { Assert.False(x.Payload.ContainsKey("mine")); Assert.Equal(1, x.Payload["voters"]); });
        Assert.DoesNotContain(m.Servidor.MensagensDeEnquete, x => x.ClientId is "b1" or "x1");

        m.Vm.DidReceivePollVote("a2", id, new[] { "o2" });
        Assert.Equal(1, m.Vm.Enquetes.Atual!.Votantes);
        Assert.Equal(new[] { "o2" }, m.Vm.Enquetes.Atual.Votos.Values.First());

        m.Servidor.MensagensDeEnquete.Clear();
        Entrar(m.Vm, "a3", "10.0.0.1", "Ana");
        Assert.DoesNotContain(m.Servidor.MensagensDeEnquete, x => x.ClientId == "a3");
        m.Vm.DidReceivePollVote("a3", id, new[] { "o2" });
        Assert.Contains(m.Servidor.MensagensDeEnquete, x => x.ClientId == "a3" && x.Type == "POLL_RESULT");
        Entrar(m.Vm, "b2", "10.0.0.2", "Bia");
        Assert.DoesNotContain(m.Servidor.MensagensDeEnquete, x => x.ClientId == "b2");
        Assert.Equal(1, m.Vm.Enquetes.Atual!.Votantes);

        m.Servidor.MensagensDeEnquete.Clear();
        m.Vm.DidReceivePollVote("b1", "id-antigo", new[] { "o0" });
        Assert.Equal(("POLL_OPENED", "b1"), (m.Servidor.MensagensDeEnquete[^1].Type, m.Servidor.MensagensDeEnquete[^1].ClientId));

        m.Servidor.MensagensDeEnquete.Clear();
        m.Vm.AbrirEnquete("Outra?", new[] { "A", "B" }, true, true);
        Assert.Null(m.Vm.RecadoDaEnquete);
        Assert.Equal(2, m.Vm.Enquetes.Abertas.Count);
        Assert.Equal(new[] { "POLL_OPENED" }, m.Servidor.MensagensDeEnquete.Select(x => x.Type));
        m.Servidor.MensagensDeEnquete.Clear();
        m.Vm.EncerrarEnquete(id);
        Assert.Equal(5, m.Servidor.MensagensDeEnquete.Count(x => x.Type == "POLL_CLOSED"));
        Assert.Single(m.Vm.Enquetes.Abertas);
        Assert.Equal("Outra?", m.Vm.Enquetes.Abertas[0].Pergunta);
    }

    [Fact]
    public async Task EnqueteParaComATransmissaoEOsAvisosEntramEmFila()
    {
        var m = Montar();
        m.Vm.AbrirSala();
        Entrar(m.Vm, "a1", "10.0.0.1", "Ana");
        await m.Vm.StartStream();
        m.Vm.AbrirEnquete("Durante?", Ops, false, false);
        m.Vm.DidReceivePollVote("a1", m.Vm.Enquetes.Atual!.Id, new[] { "o1" });
        m.Vm.TogglePause();
        m.Vm.TogglePause();
        Assert.True(m.Vm.Enquetes.TemEnqueteAberta);
        Assert.DoesNotContain(m.Servidor.MensagensDeEnquete, x => x.Type == "POLL_CLOSED");
        await m.Vm.StopStream();
        Assert.False(m.Vm.Enquetes.TemEnqueteAberta);
        Assert.Contains(m.Servidor.MensagensDeEnquete, x => x.Type == "POLL_CLOSED");
        Assert.Empty(m.Vm.Enquetes.Historico);
        Assert.Equal(1, m.Vm.Enquetes.Atual!.Votantes);
        var arquivos = Directory.GetFiles(m.Vm.PastaDasEnquetes);
        Assert.Single(arquivos);
        Assert.Equal("Lista dos participantes salva", m.Vm.AvisoDaChamada?.Texto);
        m.Vm.AvisoDaChamada = null;
        Assert.Equal("Enquetes salvas (1)", m.Vm.AvisoDaChamada?.Texto);
        Assert.Equal(Path.GetFileName(arquivos[0]), Path.GetFileName(m.Vm.AvisoDaChamada?.Arquivo));
        m.Vm.AvisoDaChamada = null;
        Assert.Null(m.Vm.AvisoDaChamada);
    }

    [Fact]
    public async Task CapturaQueCaiEncerraASEnquetesESemEnqueteNaoHaCSV()
    {
        var m = Montar();
        m.Vm.AbrirSala();
        await m.Vm.StartStream();
        m.Vm.AbrirEnquete("Cai?", Ops, false, true);
        m.Vm.CaptureDidStopUnexpectedly("O monitor foi desconectado.");
        await m.Vm.UltimaGravacao;
        Assert.False(m.Vm.Enquetes.TemEnqueteAberta);
        Assert.Single(Directory.GetFiles(m.Vm.PastaDasEnquetes));
        Assert.Equal("Enquetes salvas (1)", m.Vm.AvisoDaChamada?.Texto);
        await m.Vm.StopStream();

        var s = Montar();
        s.Vm.PastaDasEnquetes = Path.Combine(pasta, "outra");
        s.Vm.AbrirSala();
        await s.Vm.StartStream();
        await s.Vm.StopStream();
        Assert.False(Directory.Exists(s.Vm.PastaDasEnquetes));
        Assert.Null(s.Vm.AvisoDaChamada);
    }

    [Fact]
    public void ResultadosEspacadosChegamATodosQueVotaram()
    {
        var m = Montar();
        var agendados = new List<Action>();
        var t0 = new DateTime(2026, 1, 1, 12, 0, 0);
        m.Vm.EspacadorDeResultados.Agora = () => t0;
        m.Vm.EspacadorDeResultados.Agendar = (_, f) => agendados.Add(f);
        m.Vm.AbrirSala();
        Entrar(m.Vm, "a1", "10.0.0.1", "Ana");
        Entrar(m.Vm, "b1", "10.0.0.2", "Bia");
        Entrar(m.Vm, "c1", "10.0.0.3", "Caio");
        m.Vm.AbrirEnquete("Qual?", Ops, false, true);
        var id = m.Vm.Enquetes.Atual!.Id;
        m.Servidor.MensagensDeEnquete.Clear();
        int ResultadosPara(string c) => m.Servidor.MensagensDeEnquete.Count(x => x.Type == "POLL_RESULT" && x.ClientId == c);
        foreach (var (c, o) in new[] { ("a1", "o0"), ("b1", "o1"), ("c1", "o1") }) m.Vm.DidReceivePollVote(c, id, new[] { o });
        Assert.Equal(3, m.Vm.Enquetes.Atual!.Votantes);
        Assert.Equal(3, m.Servidor.MensagensDeEnquete.Count);
        Assert.True(ResultadosPara("a1") == 1 && ResultadosPara("b1") == 1 && ResultadosPara("c1") == 1);
        Assert.Single(agendados);
        agendados[0](); agendados.RemoveAt(0);
        Assert.Equal(6, m.Servidor.MensagensDeEnquete.Count);
        Assert.Equal(2, ResultadosPara("a1"));
        Assert.Equal(3, m.Servidor.MensagensDeEnquete[^1].Payload["voters"]);
        m.Vm.DidReceivePollVote("a1", id, new[] { "o2" });
        m.Vm.EncerrarEnquete();
        var antes = m.Servidor.MensagensDeEnquete.Count;
        agendados[0](); agendados.RemoveAt(0);
        Assert.Equal(antes, m.Servidor.MensagensDeEnquete.Count);
    }

    // MARK: 21 no view model (ADR-013)

    [Fact]
    public async Task JogoSoLigaForaDaTransmissaoAoVivo()
    {
        var m = Montar();
        var agendados = new List<(double, Action)>();
        m.Vm.AgendarNoJogo = (s, a) => agendados.Add((s, a));
        m.Vm.AbrirSala();
        Entrar(m.Vm, "a1", "10.0.0.1", "Ana");
        Assert.Contains(m.Servidor.MensagensDoJogo, x => x.Type == "GAME_STATE" && x.ClientId == "a1");
        Assert.True(m.Vm.PodeLigarOJogo);

        m.Vm.DefinirJogoHabilitado(true);
        m.Vm.DidReceiveGameMessage("a1", "GAME_JOIN", null, null);
        Assert.True(m.Vm.Jogo.EstaNoJogo(m.Vm.Ledger.PessoaId("a1")!));

        // Quem cai tem a tolerância para voltar antes de sair da mesa.
        m.Vm.DidClientDisconnect("a1");
        Assert.Single(agendados);
        Assert.Equal(MainViewModel.ToleranciaDaQueda, agendados[0].Item1);

        await m.Vm.StartStream();
        Assert.False(m.Vm.PodeLigarOJogo);
        Assert.False(m.Vm.Jogo.Habilitado);
        m.Vm.DefinirJogoHabilitado(true);
        Assert.False(m.Vm.Jogo.Habilitado);
        Entrar(m.Vm, "b1", "10.0.0.2", "Bia");
        m.Servidor.MensagensDoJogo.Clear();
        m.Vm.DidReceiveGameMessage("b1", "GAME_JOIN", null, null);
        Assert.False(m.Vm.Jogo.EstaNoJogo(m.Vm.Ledger.PessoaId("b1")!));
        Assert.Equal(("GAME_STATE", "b1"), (m.Servidor.MensagensDoJogo[^1].Type, m.Servidor.MensagensDoJogo[^1].ClientId));

        m.Vm.TogglePause();
        Assert.True(m.Vm.PodeLigarOJogo);
        m.Vm.DefinirJogoHabilitado(true);
        Assert.True(m.Vm.Jogo.Habilitado);
        m.Vm.TogglePause();
        Assert.False(m.Vm.Jogo.Habilitado);

        await m.Vm.StopStream();
        Assert.True(m.Vm.Jogo.Habilitado);
    }

    // MARK: Arquivos recebidos (ADR-013)

    [Fact]
    public void RecebidosAndamentoECopia()
    {
        var m = Montar();
        Assert.Equal((true, UploadReceiverService.LimitePadrao), (m.Servidor.Recebimento!.Value.Ligado, m.Servidor.Recebimento.Value.Limite));
        m.Vm.RecebimentoLigado = false;
        Assert.False(m.Servidor.Recebimento!.Value.Ligado);
        m.Vm.LimiteDeRecebimento = 50_000_000;
        Assert.Equal(50_000_000, m.Servidor.Recebimento!.Value.Limite);

        m.Servidor.OnEnvioEmAndamento!(new EnvioEmAndamento("e1", "Ana", "a.pdf", 100, 10, true));
        m.Servidor.OnEnvioEmAndamento!(new EnvioEmAndamento("e1", "Ana", "a.pdf", 100, 50, true));
        Assert.Single(m.Vm.EnviosEmAndamento);
        Assert.Equal(50, m.Vm.EnviosEmAndamento[0].Recebidos);
        m.Servidor.OnEnvioEmAndamento!(new EnvioEmAndamento("e1", "Ana", "a.pdf", 100, 100, false));
        Assert.Empty(m.Vm.EnviosEmAndamento);

        var origem = Path.Combine(pasta, "a.pdf");
        File.WriteAllText(origem, "pdf");
        m.Servidor.OnArquivoRecebido!(new ArquivoRecebido("a.pdf", "Ana", origem, 3));
        m.Servidor.OnArquivoRecebido!(new ArquivoRecebido("b.pdf", "Bia", Path.Combine(pasta, "sumiu.pdf"), 3));
        Assert.Equal("b.pdf", m.Vm.ArquivosRecebidos[0].Nome);
        var destino = Directory.CreateDirectory(Path.Combine(pasta, "destino")).FullName;
        File.WriteAllText(Path.Combine(destino, "a.pdf"), "outro");
        m.Vm.CopiarRecebidos(m.Vm.ArquivosRecebidos, destino);
        Assert.Equal("Não foi possível salvar 1 arquivo", m.Vm.RecadoDosRecebidos);
        Assert.True(File.Exists(Path.Combine(destino, "a (2).pdf")));
        m.Vm.CopiarRecebidos(new[] { m.Vm.ArquivosRecebidos[1] }, destino, "copia.pdf");
        Assert.Null(m.Vm.RecadoDosRecebidos);
        Assert.Equal("pdf", File.ReadAllText(Path.Combine(destino, "copia.pdf")));
    }

    // MARK: Apps ocultos (HiddenAppsStore)

    [Fact]
    public void AppsOcultosPersistemOrdenadosEArquivoRuimViraListaVazia()
    {
        var caminho = Path.Combine(pasta, "prefs", "apps-ocultos.json");
        var store = new HiddenAppsStore(caminho);
        Assert.Empty(store.Carregar());
        store.Salvar(new[] { new HiddenApp(@"C:\b.exe", "zoom"), new HiddenApp(@"C:\a.exe", "Chat"), new HiddenApp(@"C:\c.exe", "chat") });
        var lidos = store.Carregar();
        Assert.Equal(new[] { @"C:\a.exe", @"C:\c.exe", @"C:\b.exe" }, lidos.Select(a => a.BundleID));
        Assert.Contains("\"bundleID\"", File.ReadAllText(caminho));
        File.WriteAllText(caminho, "{ não é json");
        Assert.Empty(store.Carregar());
    }
}
