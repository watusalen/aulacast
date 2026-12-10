using System.ComponentModel;
using AulaCast.Core;

namespace AulaCast.Core.Tests;

// Dublês do TestDoubles.swift, com o mesmo contrato.

public sealed class FakePermission : IPermissaoDeTela
{
    public bool Concedida;
    public bool ProbeOk;
    public int PedidosFeitos { get; private set; }
    public FakePermission(bool concedida) { Concedida = concedida; }
    public bool IsGranted() => Concedida;
    public void Request() => PedidosFeitos++;
    public Task<bool> Probe() => Task.FromResult(ProbeOk);
}

public sealed class FakeCaptureService : ICapturaDeTela
{
    public event PropertyChangedEventHandler? PropertyChanged;
    private void Mudou(string p) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(p));

    public IReadOnlyList<DisplaySource> AvailableSources { get; set; } = Array.Empty<DisplaySource>();
    private DisplaySource? selecionada;
    public DisplaySource? SelectedSource { get => selecionada; set { selecionada = value; Mudou(nameof(SelectedSource)); } }
    public bool IsRecording { get; private set; }
    public string? ErrorMessage { get; set; }
    private VideoResolution resolucao = VideoResolution.P1080;
    public VideoResolution Resolution { get => resolucao; set { resolucao = value; Mudou(nameof(Resolution)); } }
    private int fps = 30;
    public int FrameRate { get => fps; set { fps = value; Mudou(nameof(FrameRate)); } }
    public bool MostrarOAulaCast { get; set; }
    private readonly HashSet<string> ocultos = new();
    public IReadOnlyList<HiddenApp> AppsOcultos => HiddenAppsStore.Ordenados(ocultos.Select(o => new HiddenApp(o, o)));
    public void OcultarApp(string appId, string nome) { ocultos.Add(appId); Mudou(nameof(AppsOcultos)); }
    public void MostrarApp(string appId) { ocultos.Remove(appId); Mudou(nameof(AppsOcultos)); }
    public void EsquecerTodosOsAppsOcultos() { ocultos.Clear(); Mudou(nameof(AppsOcultos)); }
    public IReceptorDeQuadros? FrameReceiver { get; set; }
    public IObservadorDaCaptura? LifecycleObserver { get; set; }

    /// Reproduz a captura que não sobe (permissão negada).
    public bool FalhaAoIniciar;
    public int Inicios { get; private set; }
    /// Quanto cada pedido demora (a janela em que um duplo clique criava duas capturas).
    public int AtrasoAoIniciarMs;

    public Task FetchAvailableSources() => Task.CompletedTask;

    public async Task StartCapture()
    {
        Inicios++;
        if (AtrasoAoIniciarMs > 0) await Task.Delay(AtrasoAoIniciarMs);
        if (FalhaAoIniciar) { ErrorMessage = "Falha ao iniciar captura: permissão negada."; IsRecording = false; return; }
        ErrorMessage = null;
        IsRecording = true;
    }

    public Task StopCapture() { IsRecording = false; return Task.CompletedTask; }
}

public sealed class FakeEncoder : ICodificadorDeVideo
{
    public Action<byte[], bool>? OutputReceiver { get; set; }
    public int Codificados;
    public void Encode(QuadroDeTela quadro) => Codificados++;
}

public sealed class FakeH264 : ICodificadorH264
{
    public Action<H264AccessUnit>? OutputReceiver { get; set; }
    public int FramesPerSecond { get; set; } = 30;
    public (int Fps, int TaxaBps)? Aplicado { get; set; }
    public int QuadrosChavePedidos, Codificados;
    public void ForceNextKeyFrame() => QuadrosChavePedidos++;
    public void Encode(QuadroDeTela quadro) => Codificados++;
}

public sealed class FakeAdvertiser : IAnuncioDeServico
{
    public bool IsAdvertising { get; private set; }
    public void StartAdvertising() => IsAdvertising = true;
    public void StopAdvertising() => IsAdvertising = false;
}

public sealed class FakeHostname : INomeNaRede
{
    public Action<string?>? OnHostnameChange { get; set; }
    public string? Ip { get; private set; }
    public void Start(string ip) => Ip = ip;
    public void Stop() => Ip = null;
    /// Simula o sistema confirmando (ou perdendo) o nome.
    public void Confirmar(string? nome) => OnHostnameChange?.Invoke(nome);
}

/// Pedir de novo com a proteção já segurada não faz nada, e soltar sem ter nada também não.
public sealed class FakeSystemActivity : IAtividadeDoSistema
{
    public int Inicios { get; private set; }
    public int Fins { get; private set; }
    public string? UltimaRazao { get; private set; }
    public bool IsHoldingActivity => Inicios > Fins;
    public void BeginTransmission(string reason)
    {
        UltimaRazao = reason;
        if (IsHoldingActivity) return;
        Inicios++;
    }
    public void EndTransmission()
    {
        if (!IsHoldingActivity) return;
        Fins++;
    }
}

public sealed class FakeServer : IServidorDeRede
{
    public bool IsRunning { get; set; }
    public int Port { get; set; } = 8080;
    public string LocalIPAddress { get; set; } = "192.168.1.10";
    public bool IsChatEnabled { get; set; } = true;
    public bool IsStudentChatVisibleToClass { get; set; }
    public IChatObserver? ChatObserver { get; set; }
    public IStudentPresenceObserver? PresenceObserver { get; set; }
    public IHandRaiseObserver? HandRaiseObserver { get; set; }
    public IPollObserver? PollObserver { get; set; }
    public IClientObserver? ClientObserver { get; set; }
    public IGameObserver? GameObserver { get; set; }
    public Action<string>? OnFailure { get; set; }
    public Action<FileDownloadStats>? OnFileDownloadUpdate { get; set; }
    public Action? OnVideoViewerNeedsKeyFrame { get; set; }
    public Action<ArquivoRecebido>? OnArquivoRecebido { get; set; }
    public Action<EnvioEmAndamento>? OnEnvioEmAndamento { get; set; }

    public int QuadrosEnviados, Inicios, Paradas, TransmissoesEncerradas;
    public bool FalhaAoIniciar;
    public List<(byte[] Data, bool Init, bool Chave)> Fragmentos = new();
    public List<(string Type, IReadOnlyDictionary<string, string>? Payload)> ControlMessages = new();
    public List<SharedFile> ArquivosCompartilhados = new();
    public List<string> MaosAbaixadas = new();
    public List<Dictionary<string, object?>>? RetratoDasEnquetes;
    public List<(string Type, Dictionary<string, object?> Payload, string? ClientId)> MensagensDeEnquete = new();
    public List<(string Type, Dictionary<string, object?> Payload, string? ClientId)> MensagensDoJogo = new();
    public List<string?> Fixacoes = new();
    public List<(string Tipo, Dictionary<string, object?> Dados)> EventosDeSessao = new();
    public Func<ConfigDeCaptura>? ProvedorDeConfiguracao;
    public Dictionary<string, object?>? ContextoDasMetricas;
    public Action? AoReabrirMetricas;
    public (bool Ligado, long Limite, string Pasta)? Recebimento;

    /// Reproduz a queda assíncrona do servidor real (porta ocupada, por exemplo).
    public void SimularFalha(string mensagem) { IsRunning = false; OnFailure?.Invoke(mensagem); }

    public void Start()
    {
        if (FalhaAoIniciar) throw new PortaPreferidaOcupadaException(Port);
        if (IsRunning) return;
        IsRunning = true;
        Inicios++;
    }
    public void Stop() { IsRunning = false; Paradas++; }
    public void BroadcastFrame(byte[] jpeg) => QuadrosEnviados++;
    public void BroadcastVideoFragment(byte[] data, bool isInitSegment, bool isKeyFrame) => Fragmentos.Add((data, isInitSegment, isKeyFrame));
    public void BroadcastChatMessage(ChatMessage message) { }
    public void BroadcastControlMessage(string type, IReadOnlyDictionary<string, string>? payload = null) => ControlMessages.Add((type, payload));
    public void UpdateSharedFiles(IReadOnlyList<SharedFile> files) => ArquivosCompartilhados = files.ToList();
    public void LowerHand(string clientId) => MaosAbaixadas.Add(clientId);
    public void UpdatePinnedMessage(string? text) => Fixacoes.Add(text);
    public void ConfigurarSessaoDeMetricas(Dictionary<string, object?> contexto,
        Func<IReadOnlyDictionary<string, Dictionary<string, object>>>? tempos, Func<ConfigDeCaptura>? configuracao)
    { ContextoDasMetricas = contexto; ProvedorDeConfiguracao = configuracao; }
    public void RegistrarEventoDeSessao(string tipo, Dictionary<string, object?> dados) => EventosDeSessao.Add((tipo, dados));
    public void ReabrirSessaoDeMetricas() => AoReabrirMetricas?.Invoke();
    public void EncerrarTransmissao() => TransmissoesEncerradas++;
    public void PublishPolls(List<Dictionary<string, object?>> snapshots) => RetratoDasEnquetes = snapshots;
    public void SendPollMessage(string type, Dictionary<string, object?> payload, string? clientId) => MensagensDeEnquete.Add((type, payload, clientId));
    public void SendGameMessage(string type, Dictionary<string, object?> payload, string? clientId) => MensagensDoJogo.Add((type, payload, clientId));
    public void ConfigurarRecebimento(bool ligado, long limiteBytes, string pasta) => Recebimento = (ligado, limiteBytes, pasta);
}
