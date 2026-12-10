using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Reflection;
using System.Text;

namespace AulaCast.Core;

/// A porta preferida está em uso por outro aplicativo (o servidor tenta de novo antes de usar a reserva).
public sealed class PortaPreferidaOcupadaException : Exception
{
    public int Porta { get; }
    public PortaPreferidaOcupadaException(int porta) : base($"Porta {porta} ocupada") { Porta = porta; }
}

/// Parâmetros do codificador H.264 que o servidor conta no `DEBUG_INFO` (`H264FrameEncoder` do Mac).
public static class ParametrosDoCodificador
{
    public const int TaxaMinimaBps = 1_200_000;
    public const int TaxaMaximaBps = 4_000_000;
    public const double IntervaloMaxEntreChavesSeg = 2.0;
    /// Bits por pixel por quadro para a taxa média (~2,5 Mbps em 1080p30) e folga dos picos.
    public const double BitsPorPixelPorQuadro = 0.04, MultiplicadorDoTeto = 1.5;

    public static int TaxaMediaBps(int largura, int altura, int fps)
    {
        var bruta = (double)largura * altura * Math.Max(1, fps) * BitsPorPixelPorQuadro;
        return (int)Math.Min(Math.Max(bruta, TaxaMinimaBps), TaxaMaximaBps);
    }

    /// Média alvo, teto de picos (bytes numa janela de 1 s) e intervalo máximo entre quadros-chave, em quadros.
    public static (int TaxaMediaBps, int TetoEmBytes, int IntervaloChaveQuadros) ParametrosDeTaxa(int largura, int altura, int fps)
    {
        fps = Math.Max(1, fps);
        var media = TaxaMediaBps(largura, altura, fps);
        return (media, (int)(media * MultiplicadorDoTeto / 8), (int)IntervaloMaxEntreChavesSeg * fps);
    }
}

/// Uma interface de rede ativa com endereço IPv4. `Tipo`: "wifi", "cabo" ou nulo.
public sealed record InterfaceDeRede(string Nome, string Ip, string? Tipo = null);

/// CPU e memória do próprio app, para o arquivo da sessão (`ProcessSampler`). CPU: 100 = um núcleo;
/// memória: conjunto de trabalho privado (o "Memória" do Gerenciador de Tarefas).
public sealed class ProcessSampler
{
    private readonly object trava = new();
    private TimeSpan cpuAnterior;
    private long relogioAnterior;

    public ProcessSampler()
    {
        using var p = Process.GetCurrentProcess();
        cpuAnterior = p.TotalProcessorTime;
        relogioAnterior = Stopwatch.GetTimestamp();
    }

    public (double CpuPct, double MemMB) Amostrar()
    {
        lock (trava)
        {
            using var p = Process.GetCurrentProcess();
            var agora = Stopwatch.GetTimestamp();
            var cpu = p.TotalProcessorTime;
            var decorrido = (agora - relogioAnterior) / (double)Stopwatch.Frequency;
            var pct = decorrido > 0 ? Math.Max(0, (cpu - cpuAnterior).TotalSeconds / decorrido * 100) : 0;
            cpuAnterior = cpu;
            relogioAnterior = agora;
            return (pct, p.PrivateMemorySize64 / 1_048_576.0);
        }
    }
}

/// Fatos do computador e da rede para o `inicio` do arquivo da sessão (`SessionEnvironment`).
public static class SessionEnvironment
{
    /// Modelo do computador; o app de Windows liga isto ao WMI. Padrão: "desconhecido".
    public static Func<string> ModeloDoPC { get; set; } = () => "desconhecido";
    /// Wi-Fi do computador (rssi, ruido, taxaTxMbps, canal) ou nulo fora do Wi-Fi; o app liga à WLAN API.
    public static Func<Dictionary<string, object?>?> Wifi { get; set; } = () => null;

    public static Dictionary<string, object?> FatosDoPC() => new()
    {
        ["windows"] = System.Runtime.InteropServices.RuntimeInformation.OSDescription,
        ["modeloPC"] = ModeloDoPC(),
        ["nucleos"] = System.Environment.ProcessorCount,
        ["interfaces"] = NetworkListenerService.InterfacesAtivas().Select(i => new Dictionary<string, object?> { ["nome"] = i.Nome, ["ip"] = i.Ip }).ToList(),
    };
}

/// Escuta de rede e roteamento HTTP/WebSocket (`NetworkListenerService`): HTTP/1.1 escrito à mão
/// sobre TCP, como no Mac, para cada resposta sair byte a byte igual.
public sealed class NetworkListenerService : IServidorDeRede
{
    public bool IsRunning { get; private set; }
    /// A porta em que o servidor está (ou ficará) no ar. Com reserva, escolhida a cada `Start()`.
    public int Port { get; private set; }
    private readonly int portaPreferida;
    private readonly int? portaReserva;
    private int falhasNaPreferida;
    public const int FalhasAteAReserva = 3;
    /// Pausa entre as cinco tentativas de abrir a preferida (os testes encurtam).
    public double EsperaEntreTentativas { get; set; } = 0.1;

    /// Endereço que o anfitrião passa para a turma, relido a cada consulta.
    public string LocalIPAddress => EnderecoLocal() ?? "127.0.0.1";

    public bool IsChatEnabled { get => webSocketHandler.IsChatEnabled; set => webSocketHandler.IsChatEnabled = value; }
    public bool IsStudentChatVisibleToClass { get => webSocketHandler.IsStudentChatVisibleToClass; set => webSocketHandler.IsStudentChatVisibleToClass = value; }

    public IChatObserver? ChatObserver { get => webSocketHandler.ChatObserver; set => webSocketHandler.ChatObserver = value; }
    public IStudentPresenceObserver? PresenceObserver { get => webSocketHandler.PresenceObserver; set => webSocketHandler.PresenceObserver = value; }
    public IPollObserver? PollObserver { get => webSocketHandler.PollObserver; set => webSocketHandler.PollObserver = value; }
    public IGameObserver? GameObserver { get => webSocketHandler.GameObserver; set => webSocketHandler.GameObserver = value; }
    public IClientObserver? ClientObserver { get => webSocketHandler.ClientObserver; set => webSocketHandler.ClientObserver = value; }
    public IHandRaiseObserver? HandRaiseObserver { get => webSocketHandler.HandRaiseObserver; set => webSocketHandler.HandRaiseObserver = value; }

    public Action<string>? OnFailure { get; set; }
    public Action<EnvioEmAndamento>? OnEnvioEmAndamento { get => uploads.AoAndamento; set => uploads.AoAndamento = value; }
    public Action<ArquivoRecebido>? OnArquivoRecebido { get => uploads.AoReceber; set => uploads.AoReceber = value; }
    public Action<FileDownloadStats>? OnFileDownloadUpdate { get => downloads.OnEstatisticas; set => downloads.OnEstatisticas = value; }
    public Action? OnVideoViewerNeedsKeyFrame { get => mp4StreamerService.OnNeedsKeyFrame; set => mp4StreamerService.OnNeedsKeyFrame = value; }

    private Socket? listener;
    private CancellationTokenSource? parar;
    private readonly HashSet<IConexao> connections = new(ReferenceEqualityComparer.Instance);
    private readonly object connectionsLock = new();

    /// Teto do cabeçalho HTTP acumulado antes de desistir da conexão.
    public const int MaxRequestHeaderBytes = 64 * 1024;

    private readonly StaticFileProviderService staticFileProvider;
    private readonly MJPEGStreamerService streamerService = new();
    private readonly MP4StreamerService mp4StreamerService = new();
    private readonly WebSocketHandlerService webSocketHandler;
    private readonly FileDownloadService downloads = new();
    private readonly UploadReceiverService uploads = new();

    /// Acesso para os testes e para o app (mesmos objetos que o servidor usa).
    public WebSocketHandlerService WebSocket => webSocketHandler;
    public UploadReceiverService Uploads => uploads;

    /// `fallbackPort`: reserva para quando `port` estiver em uso por outro aplicativo (nulo = sem reserva).
    public NetworkListenerService(int port, string webAssetsPath, int? fallbackPort = null, bool vigiarOciosas = true)
    {
        Port = port;
        portaPreferida = port;
        portaReserva = fallbackPort;
        staticFileProvider = new StaticFileProviderService(webAssetsPath);
        webSocketHandler = new WebSocketHandlerService(vigiarOciosas: vigiarOciosas);
        var envios = uploads;
        webSocketHandler.AoPedirEnvio = (clientId, nome, arquivo, tamanho) => envios.Pedir(clientId, nome, arquivo, tamanho);
        webSocketHandler.InfoDeDepuracao = InfoDeDepuracao;
        void EventoDeSessao(string tipo, Dictionary<string, object?> dados) => ArquivoParaEvento()?.Registrar(tipo, dados);
        webSocketHandler.OnEvento = EventoDeSessao;
        mp4StreamerService.OnEvento = EventoDeSessao;
    }

    public static string Versao =>
        Assembly.GetEntryAssembly()?.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion?.Split('+')[0] ?? "dev";

    /// Payload do `DEBUG_INFO`: só fatos que o servidor já conhece.
    public Dictionary<string, object?> InfoDeDepuracao() => new()
    {
        ["versao"] = Versao,
        ["porta"] = Port,
        ["ip"] = LocalIPAddress,
        ["h264"] = true,
        ["h264TaxaMinBps"] = ParametrosDoCodificador.TaxaMinimaBps,
        ["h264TaxaMaxBps"] = ParametrosDoCodificador.TaxaMaximaBps,
        ["quadroChaveMaxSeg"] = ParametrosDoCodificador.IntervaloMaxEntreChavesSeg,
        ["maxMp4PorIp"] = MP4StreamerService.MaxConexoesPorIP,
        ["maxMp4Total"] = MP4StreamerService.MaxConexoesTotal,
        ["filaMaxBytes"] = MP4StreamerService.FilaMaxBytes,
        ["filaMaxMs"] = 1000,
        ["pedidoQuadroChaveMs"] = 1000,
    };

    /// Sobe o servidor. Já no ar, não faz nada (subir um segundo na mesma porta derrubaria o primeiro).
    public void Start()
    {
        if (IsRunning) return;
        Port = EscolherPorta();
        Socket socket;
        try { socket = AbrirSocket(Port); }
        catch (SocketException erro)
        {
            IsRunning = false;
            var mensagem = erro.SocketErrorCode is SocketError.AddressAlreadyInUse or SocketError.AccessDenied
                ? $"Outro aplicativo está usando a conexão necessária (porta {Port}). Feche-o: o AulaCast tenta de novo sozinho"
                : "A conexão com os participantes foi interrompida. O AulaCast tenta reabrir a sala sozinho";
            // Como no Mac, a falha chega depois, pelo aviso, e não como exceção de `Start()`.
            var aviso = OnFailure;
            _ = Task.Run(() => aviso?.Invoke(mensagem));
            return;
        }
        if (Port == 0) Port = ((IPEndPoint)socket.LocalEndPoint!).Port;
        listener = socket;
        parar = new CancellationTokenSource();
        IsRunning = true;
        _ = Task.Run(() => AceitarConexoes(socket, parar.Token));
        IniciarMedicao();
    }

    /// Socket de escuta nas duas pilhas. No Windows, exclusivo: sem isso outro app conseguiria abrir
    /// a mesma porta por cima (e o AulaCast, a de outro).
    private static Socket AbrirSocket(int porta)
    {
        Socket s;
        try
        {
            s = new Socket(AddressFamily.InterNetworkV6, SocketType.Stream, ProtocolType.Tcp) { DualMode = true };
            if (OperatingSystem.IsWindows()) s.ExclusiveAddressUse = true;
            s.Bind(new IPEndPoint(IPAddress.IPv6Any, porta));
        }
        catch (SocketException e) when (e.SocketErrorCode is SocketError.AddressFamilyNotSupported or SocketError.ProtocolNotSupported)
        {
            s = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            if (OperatingSystem.IsWindows()) s.ExclusiveAddressUse = true;
            s.Bind(new IPEndPoint(IPAddress.Any, porta));
        }
        s.Listen(512);
        return s;
    }

    /// A preferida (a 80, que dispensa o `:porta`) se livre. Ocupada, espera um pouco e lança
    /// `PortaPreferidaOcupadaException`; só depois de `FalhasAteAReserva` falhas seguidas usa a reserva.
    private int EscolherPorta()
    {
        if (portaReserva is not { } reserva || reserva == portaPreferida) return portaPreferida;
        for (int i = 0; i < 5; i++)
        {
            if (PortaLivre(portaPreferida)) { falhasNaPreferida = 0; return portaPreferida; }
            if (i < 4) Thread.Sleep(TimeSpan.FromSeconds(EsperaEntreTentativas));
        }
        falhasNaPreferida++;
        if (falhasNaPreferida >= FalhasAteAReserva) return reserva;
        Port = portaPreferida;
        throw new PortaPreferidaOcupadaException(portaPreferida);
    }

    /// Tenta reservar a porta e a solta na hora. No Windows sem SO_REUSEADDR (lá ele deixa abrir por
    /// cima de outro app); "acesso negado" (a 80 tomada pelo HTTP.sys) também conta como ocupada.
    public static bool PortaLivre(int porta)
    {
        try
        {
            using var s = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            if (OperatingSystem.IsWindows()) s.ExclusiveAddressUse = true;
            else s.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
            s.Bind(new IPEndPoint(IPAddress.Any, porta));
            return true;
        }
        catch (SocketException) { return false; }
    }

    private async Task AceitarConexoes(Socket socket, CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            Socket cliente;
            try { cliente = await socket.AcceptAsync(token).ConfigureAwait(false); }
            catch (OperationCanceledException) { return; }
            catch (ObjectDisposedException) { return; }
            catch (SocketException) when (token.IsCancellationRequested) { return; }
            catch (SocketException)
            {
                IsRunning = false;
                OnFailure?.Invoke("A conexão com os participantes foi interrompida. O AulaCast tenta reabrir a sala sozinho");
                return;
            }
            _ = Task.Run(() => HandleConnection(cliente));
        }
    }

    // MARK: Arquivo da sessão (métricas)

    /// Pasta do arquivo da sessão (permanente, ADR-006); os testes trocam por uma temporária.
    public string DiretorioDeMetricas { get; set; } = MetricsFileLogger.DiretorioPadrao;
    public int LimiteDoArquivoDeMetricas { get; set; } = MetricsFileLogger.LimitePadraoBytes;

    private readonly object metricasLock = new();
    private MetricsFileLogger? arquivoDeMetricas;
    private Dictionary<string, object?> contextoDaCaptura = new();
    private Func<IReadOnlyDictionary<string, Dictionary<string, object>>>? temposDaSessao;
    private ProcessSampler amostrador = new();
    private bool pausada;
    private Func<ConfigDeCaptura>? provedorDeConfiguracao;

    public void ConfigurarSessaoDeMetricas(Dictionary<string, object?> contexto,
        Func<IReadOnlyDictionary<string, Dictionary<string, object>>>? tempos, Func<ConfigDeCaptura>? configuracao)
    {
        contextoDaCaptura = contexto;
        temposDaSessao = tempos;
        provedorDeConfiguracao = configuracao;
    }

    /// Linha de evento no arquivo da sessão (`pausa`/`retomada` também ligam `pausada` nas amostras).
    public void RegistrarEventoDeSessao(string tipo, Dictionary<string, object?> dados)
    {
        MetricsFileLogger? arquivo;
        lock (metricasLock)
        {
            if (tipo == "pausa") pausada = true; else if (tipo == "retomada") pausada = false;
            arquivo = arquivoDeMetricas;
        }
        arquivo?.Registrar(tipo, dados);
    }

    /// Fecha o arquivo atual (se houver) e abre outro: é o arquivo da transmissão que começa.
    public void ReabrirSessaoDeMetricas()
    {
        if (!IsRunning) return;
        FecharArquivoDeMetricas();
        lock (metricasLock) IniciarArquivoDeMetricas();
    }

    private void FecharArquivoDeMetricas()
    {
        MetricsFileLogger? antigo;
        lock (metricasLock) { antigo = arquivoDeMetricas; arquivoDeMetricas = null; }
        antigo?.Encerrar(temposDaSessao?.Invoke());
    }

    /// Na sala de espera o arquivo nasce no primeiro evento. Nulo com o servidor parado.
    private MetricsFileLogger? ArquivoParaEvento()
    {
        lock (metricasLock)
        {
            if (arquivoDeMetricas is null && IsRunning) IniciarArquivoDeMetricas();
            return arquivoDeMetricas;
        }
    }

    /// O que `Stop()` fazia por transmissão, sem derrubar a escuta nem os WebSockets (sala de espera).
    public void EncerrarTransmissao()
    {
        streamerService.Reset();
        mp4StreamerService.Reset();
        FecharArquivoDeMetricas();
    }

    /// Chamar com `metricasLock` tomado.
    private void IniciarArquivoDeMetricas()
    {
        var arquivo = new MetricsFileLogger(DiretorioDeMetricas, LimiteDoArquivoDeMetricas);
        var contexto = SessionEnvironment.FatosDoPC();
        var info = InfoDeDepuracao();
        contexto["app"] = info["versao"] ?? "dev";
        contexto["ip"] = info["ip"] ?? "";
        contexto["limites"] = new Dictionary<string, object?>
        {
            ["maxMp4PorIp"] = MP4StreamerService.MaxConexoesPorIP, ["maxMp4Total"] = MP4StreamerService.MaxConexoesTotal,
            ["filaMaxBytes"] = MP4StreamerService.FilaMaxBytes, ["filaMaxMs"] = 1000,
        };
#if DEBUG
        contexto["debug"] = true;
#else
        contexto["debug"] = false;
#endif
        foreach (var (k, v) in contextoDaCaptura) contexto[k] = v;
        pausada = false;
        amostrador = new ProcessSampler();
        arquivo.Iniciar(Port, contexto: contexto);
        arquivoDeMetricas = arquivo;
    }

    /// Caminho do `.jsonl` da sessão atual (nulo sem arquivo aberto).
    public string? CaminhoDoArquivoDeMetricas { get { lock (metricasLock) return arquivoDeMetricas?.Arquivo; } }

    // MARK: Medição do vídeo

    public StreamSnapshot StreamSnapshot() => Mesclar(streamerService.Snapshot(), mp4StreamerService.Snapshot());

    /// Separa as chaves dos participantes H.264 das do MJPEG (cada serviço numera a partir de 1).
    public const ulong MarcaDeAlunoMP4 = 1UL << 63;

    /// Quadros publicados: o maior dos dois (as duas rotas contam o mesmo quadro). Bytes: soma.
    public static StreamSnapshot Mesclar(StreamSnapshot mjpeg, StreamSnapshot mp4)
    {
        var r = MJPEGStreamerService.Copiar(mjpeg);
        r.QuadrosPublicados = Math.Max(mjpeg.QuadrosPublicados, mp4.QuadrosPublicados);
        r.BytesEnviados = unchecked(mjpeg.BytesEnviados + mp4.BytesEnviados);
        foreach (var (serie, quadros) in mp4.QuadrosPorAluno)
        {
            var chave = serie | MarcaDeAlunoMP4;
            r.QuadrosPorAluno[chave] = quadros;
            if (mp4.IpPorAluno.TryGetValue(serie, out var ip)) r.IpPorAluno[chave] = ip;
            if (mp4.BytesPorAluno.TryGetValue(serie, out var b)) r.BytesPorAluno[chave] = b;
            if (mp4.EstourosPorAluno.TryGetValue(serie, out var e)) r.EstourosPorAluno[chave] = e;
        }
        return r;
    }

    public const double IntervaloDasMetricas = 2;
    private Timer? medidor;

    private void IniciarMedicao()
    {
        medidor?.Dispose();
        var anterior = StreamSnapshot();
        var instanteAnterior = Stopwatch.GetTimestamp();
        var ocupado = 0;
        medidor = new Timer(_ =>
        {
            if (Interlocked.Exchange(ref ocupado, 1) == 1) return;
            try
            {
                var atual = StreamSnapshot();
                var agora = Stopwatch.GetTimestamp();
                var segundos = (agora - instanteAnterior) / (double)Stopwatch.Frequency;
                var taxa = StreamRates.Entre(anterior, atual, segundos);
                var conexoes = StreamAttribution.Medidas(anterior, atual, segundos);
                anterior = atual;
                instanteAnterior = agora;
                if (taxa is not null) PublicarMetricas(taxa, conexoes);
            }
            catch (Exception) { }
            finally { Volatile.Write(ref ocupado, 0); }
        }, null, TimeSpan.FromSeconds(IntervaloDasMetricas), TimeSpan.FromSeconds(IntervaloDasMetricas));
    }

    /// Manda `METRICS_TABLE` e grava a amostra no arquivo da sessão (quieto sem participantes com vídeo).
    public void PublicarMetricas(StreamRates taxa, IEnumerable<MedidaDeConexao>? conexoes = null)
    {
        var bytesTotais = (long)Math.Min(StreamSnapshot().BytesEnviados, long.MaxValue);
        var resumo = new Dictionary<string, object?>
        {
            ["alunos"] = taxa.Alunos,
            ["alunosH264"] = mp4StreamerService.ActiveStreamCount,
            ["alunosMJPEG"] = streamerService.ActiveStreamCount,
            ["telaFps"] = taxa.FpsDaTela,
            ["mediaFps"] = taxa.FpsMedioPorAluno,
            ["minimoFps"] = taxa.FpsMinimoPorAluno,
            ["mbps"] = taxa.MegabitsPorSegundo,
            ["estourosDeFila"] = mp4StreamerService.EstourosDeFila,
            ["pedidosDeQuadroChave"] = mp4StreamerService.PedidosDeQuadroChave,
            ["bytesTotais"] = bytesTotais,
        };
        var linhas = webSocketHandler.BroadcastMetricsTable(resumo);
        ProcessSampler amostradorAtual;
        MetricsFileLogger? arquivo;
        bool estavaPausada;
        lock (metricasLock) { amostradorAtual = amostrador; arquivo = arquivoDeMetricas; estavaPausada = pausada; }
        var uso = amostradorAtual.Amostrar();
        if (arquivo is not null && (linhas.Count > 0 || taxa.Alunos > 0))
        {
            arquivo.RegistrarAmostra(taxa.Alunos, mp4StreamerService.ActiveStreamCount, streamerService.ActiveStreamCount,
                taxa.FpsDaTela, taxa.FpsMedioPorAluno, taxa.FpsMinimoPorAluno, taxa.MegabitsPorSegundo,
                mp4StreamerService.EstourosDeFila, mp4StreamerService.PedidosDeQuadroChave, bytesTotais,
                uso.CpuPct, uso.MemMB, estavaPausada, wifi: SessionEnvironment.Wifi(),
                config: provedorDeConfiguracao?.Invoke() ?? new ConfigDeCaptura(),
                linhasDeAluno: webSocketHandler.LinhasDeAluno(conexoes ?? Array.Empty<MedidaDeConexao>()));
        }
    }

    public void Stop()
    {
        medidor?.Dispose();
        medidor = null;
        webSocketHandler.DescarregarEntradas();
        IsRunning = false;
        FecharArquivoDeMetricas();
        parar?.Cancel();
        try { listener?.Dispose(); } catch { }
        listener = null;

        List<IConexao> abertas;
        lock (connectionsLock) { abertas = connections.ToList(); connections.Clear(); }
        foreach (var c in abertas) c.Cancelar();

        // Sessão nova começa sem o quadro nem o estado da anterior.
        streamerService.Reset();
        mp4StreamerService.Reset();
        webSocketHandler.Reset();
        uploads.Reset();
        IsRunning = false;
    }

    /// Participantes com o vídeo aberto agora (`/stream` MJPEG e `/stream.mp4` H.264).
    public int ActiveStreamCount => streamerService.ActiveStreamCount + mp4StreamerService.ActiveStreamCount;

    public void BroadcastFrame(byte[] jpeg) => streamerService.UpdateFrame(jpeg);
    public void BroadcastVideoFragment(byte[] data, bool isInitSegment, bool isKeyFrame) => mp4StreamerService.DidReceiveFragment(data, isInitSegment, isKeyFrame);
    public void BroadcastChatMessage(ChatMessage m) => webSocketHandler.BroadcastChatMessage(m);
    public void BroadcastControlMessage(string type, IReadOnlyDictionary<string, string>? payload = null) => webSocketHandler.BroadcastControlMessage(type, payload);

    public void UpdateSharedFiles(IReadOnlyList<SharedFile> files)
    {
        downloads.Atualizar(files);
        webSocketHandler.AnunciarArquivos(files);
    }

    public void LowerHand(string clientId) => webSocketHandler.AbaixarMao(clientId);
    public void UpdatePinnedMessage(string? text) => webSocketHandler.FixarMensagem(text);

    public void ConfigurarRecebimento(bool ligado, long limiteBytes, string pasta)
    {
        uploads.Configurar(ligado, limiteBytes, pasta);
        var retrato = new Dictionary<string, object?> { ["enabled"] = ligado, ["maxBytes"] = (int)Math.Min(limiteBytes, int.MaxValue) };
        webSocketHandler.AnunciarRecebimento(retrato);
        webSocketHandler.EnviarEnquete("UPLOAD_CONFIG", retrato, null);
    }

    public void SendGameMessage(string type, Dictionary<string, object?> payload, string? clientId) => webSocketHandler.EnviarEnquete(type, payload, clientId);
    public void PublishPoll(Dictionary<string, object?>? snapshot) => webSocketHandler.AnunciarEnquete(snapshot);
    public void PublishPolls(List<Dictionary<string, object?>> snapshots) => webSocketHandler.AnunciarEnquetes(snapshots);
    public void SendPollMessage(string type, Dictionary<string, object?> payload, string? clientId) => webSocketHandler.EnviarEnquete(type, payload, clientId);

    // MARK: Conexões

    private async Task HandleConnection(Socket socket)
    {
        var conexao = new ConexaoTcp(socket);
        lock (connectionsLock) connections.Add(conexao);
        conexao.AoFechar += () => { lock (connectionsLock) connections.Remove(conexao); };
        await ReceiveRequest(conexao).ConfigureAwait(false);
    }

    /// Lê a requisição até o fim dos cabeçalhos antes de decidir (ela pode chegar partida).
    private async Task ReceiveRequest(IConexao conexao)
    {
        var buffer = new List<byte>();
        var leitura = new byte[65536];
        int fim;
        while (true)
        {
            int n;
            try { n = await conexao.ReceberAsync(leitura).ConfigureAwait(false); }
            catch (Exception) { conexao.Cancelar(); return; }
            buffer.AddRange(leitura.AsSpan(0, n).ToArray());
            // Cabeçalho maior que isto não é de navegador: é erro ou abuso.
            if (buffer.Count > MaxRequestHeaderBytes) { conexao.Cancelar(); return; }
            fim = FimDosCabecalhos(buffer);
            if (fim >= 0) break;
            if (n == 0) { conexao.Cancelar(); return; } // fechou antes de terminar a requisição
        }

        var bytes = buffer.ToArray();
        var req = Encoding.UTF8.GetString(bytes, 0, fim);
        var (metodo, caminho) = LinhaDeRequisicao(req);

        if (PedeWebSocket(req)) webSocketHandler.HandleHandshake(conexao, req);
        else if (metodo == "GET" && caminho == "/stream") streamerService.ServeStream(conexao);
        else if (metodo == "GET" && caminho == "/stream.mp4") mp4StreamerService.ServeStream(conexao);
        else if (metodo == "POST" && caminho.StartsWith(UploadReceiverService.RotaDoEnvio, StringComparison.Ordinal))
            await uploads.Serve(conexao, caminho, req, bytes[fim..]).ConfigureAwait(false);
        else if (metodo == "GET" && caminho.StartsWith(FileDownloadService.PrefixoDaRota, StringComparison.Ordinal))
            await downloads.Serve(conexao, caminho).ConfigureAwait(false);
        else staticFileProvider.Serve(conexao, req);
    }

    /// Posição logo depois de `\r\n\r\n`, ou -1.
    private static int FimDosCabecalhos(List<byte> b)
    {
        for (int i = 3; i < b.Count; i++)
            if (b[i - 3] == '\r' && b[i - 2] == '\n' && b[i - 1] == '\r' && b[i] == '\n') return i + 1;
        return -1;
    }

    /// Método e caminho (sem a query string) da primeira linha da requisição.
    public static (string Metodo, string Caminho) LinhaDeRequisicao(string req)
    {
        int fim = req.IndexOfAny(new[] { '\r', '\n' });
        var primeira = fim >= 0 ? req[..fim] : req;
        var partes = primeira.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (partes.Length < 2) return ("", "");
        var caminho = partes[1].Split('?', 2)[0];
        return (partes[0].ToUpperInvariant(), caminho);
    }

    /// Verdadeiro se algum cabeçalho `Upgrade` pede websocket.
    public static bool PedeWebSocket(string req) =>
        req.Split("\r\n").Skip(1).Any(linha =>
        {
            int i = linha.IndexOf(':');
            return i >= 0 && linha[..i].Trim().Equals("upgrade", StringComparison.OrdinalIgnoreCase)
                && linha[(i + 1)..].Contains("websocket", StringComparison.OrdinalIgnoreCase);
        });

    // MARK: Endereço para a turma

    public static string? EnderecoLocal()
    {
        var ativas = InterfacesAtivas();
        return MelhorEndereco(ativas, ativas.FirstOrDefault(i => i.Tipo == "wifi")?.Nome);
    }

    /// Escolhe o endereço a mostrar. Wi-Fi primeiro (é por ele que a turma entra), depois cabo.
    /// Fora: túneis, AirDrop, ponte, compartilhamento, loopback e 169.254.x.x (sem roteador).
    public static string? MelhorEndereco(IReadOnlyList<InterfaceDeRede> candidatos, string? interfaceWiFi = null)
    {
        var uteis = candidatos.Where(c =>
        {
            var n = c.Nome;
            if (n.StartsWith("utun") || n.StartsWith("awdl") || n.StartsWith("llw") || n.StartsWith("bridge") || n == "ap1" || n == "lo0") return false;
            return !c.Ip.StartsWith("169.254.") && c.Ip.Length > 0;
        });

        int Prioridade(InterfaceDeRede i)
        {
            if (interfaceWiFi is not null && i.Nome == interfaceWiFi) return 0;
            if (i.Nome == "en0") return 1;
            if (i.Nome == "en1") return 2;
            return i.Nome.StartsWith("en") || i.Tipo == "cabo" ? 3 : 4;
        }

        // Empate pelo nome, para a escolha não mudar sozinha entre execuções.
        return uteis.OrderBy(Prioridade).ThenBy(i => i.Nome, StringComparer.Ordinal).FirstOrDefault()?.Ip;
    }

    /// Interfaces no ar com IPv4, sem loopback, túnel nem adaptador virtual (Hyper-V, VirtualBox, VMware).
    public static List<InterfaceDeRede> InterfacesAtivas()
    {
        var lista = new List<InterfaceDeRede>();
        NetworkInterface[] todas;
        try { todas = NetworkInterface.GetAllNetworkInterfaces(); }
        catch (NetworkInformationException) { return lista; }
        foreach (var ni in todas)
        {
            if (ni.OperationalStatus != OperationalStatus.Up) continue;
            if (ni.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;
            var d = ni.Description + " " + ni.Name;
            if (d.Contains("Virtual", StringComparison.OrdinalIgnoreCase) || d.Contains("vEthernet", StringComparison.OrdinalIgnoreCase)
                || d.Contains("VMware", StringComparison.OrdinalIgnoreCase) || d.Contains("Hyper-V", StringComparison.OrdinalIgnoreCase)) continue;
            string? tipo = ni.NetworkInterfaceType == NetworkInterfaceType.Wireless80211 ? "wifi"
                : ni.NetworkInterfaceType is NetworkInterfaceType.Ethernet or NetworkInterfaceType.GigabitEthernet or NetworkInterfaceType.FastEthernetT ? "cabo"
                : null;
            IPInterfaceProperties props;
            try { props = ni.GetIPProperties(); } catch (NetworkInformationException) { continue; }
            foreach (var a in props.UnicastAddresses)
                if (a.Address.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(a.Address))
                    lista.Add(new InterfaceDeRede(ni.Name, a.Address.ToString(), tipo));
        }
        return lista;
    }
}
