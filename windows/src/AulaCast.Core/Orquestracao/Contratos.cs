using System.ComponentModel;

namespace AulaCast.Core;

// Contratos entre o MainViewModel e os serviços (pasta `core/` do Mac). O núcleo depende só destas
// interfaces; o app de Windows entrega as implementações (captura, codificadores, mDNS) e os testes, dublês.

/// O servidor da aula (`NetworkServerProtocol`). `NetworkListenerService` é a implementação real.
public interface IServidorDeRede
{
    bool IsRunning { get; }
    int Port { get; }
    string LocalIPAddress { get; }
    bool IsChatEnabled { get; set; }
    bool IsStudentChatVisibleToClass { get; set; }

    IChatObserver? ChatObserver { get; set; }
    IStudentPresenceObserver? PresenceObserver { get; set; }
    IHandRaiseObserver? HandRaiseObserver { get; set; }
    IPollObserver? PollObserver { get; set; }
    IClientObserver? ClientObserver { get; set; }
    IGameObserver? GameObserver { get; set; }

    /// O servidor caiu depois de subir (chega de outra thread).
    Action<string>? OnFailure { get; set; }
    Action<FileDownloadStats>? OnFileDownloadUpdate { get; set; }
    Action? OnVideoViewerNeedsKeyFrame { get; set; }
    Action<ArquivoRecebido>? OnArquivoRecebido { get; set; }
    Action<EnvioEmAndamento>? OnEnvioEmAndamento { get; set; }

    /// Lança se a porta preferida está ocupada (a sala tenta de novo sozinha).
    void Start();
    void Stop();
    void BroadcastFrame(byte[] jpeg);
    void BroadcastVideoFragment(byte[] data, bool isInitSegment, bool isKeyFrame);
    void BroadcastChatMessage(ChatMessage message);
    void BroadcastControlMessage(string type, IReadOnlyDictionary<string, string>? payload = null);
    void UpdateSharedFiles(IReadOnlyList<SharedFile> files);
    void LowerHand(string clientId);
    void UpdatePinnedMessage(string? text);

    void ConfigurarSessaoDeMetricas(Dictionary<string, object?> contexto,
        Func<IReadOnlyDictionary<string, Dictionary<string, object>>>? tempos, Func<ConfigDeCaptura>? configuracao);
    void RegistrarEventoDeSessao(string tipo, Dictionary<string, object?> dados);
    void ReabrirSessaoDeMetricas();
    void EncerrarTransmissao();

    void PublishPolls(List<Dictionary<string, object?>> snapshots);
    void SendPollMessage(string type, Dictionary<string, object?> payload, string? clientId);
    void SendGameMessage(string type, Dictionary<string, object?> payload, string? clientId);
    void ConfigurarRecebimento(bool ligado, long limiteBytes, string pasta);
}

/// Um quadro da captura. `Superficie` é o objeto da plataforma (no Windows, a textura Direct3D do
/// Windows.Graphics.Capture); o núcleo só o repassa aos codificadores.
public sealed record QuadroDeTela(int Width, int Height, TimeSpan Tempo, object? Superficie = null);

/// Quem recebe cada quadro capturado (`FrameReceiverProtocol`). Chamado na thread da captura.
public interface IReceptorDeQuadros
{
    void DidReceiveFrame(QuadroDeTela quadro);
}

/// O que a captura conta ao app (`CaptureLifecycleObserverProtocol`).
public interface IObservadorDaCaptura
{
    void CaptureDidStopUnexpectedly(string reason);
    void CaptureDidReportError(string message);
    void CaptureSourceDidDisappear(string sourceName);
    void CaptureSourceIsAvailableAgain();
}

/// A captura de tela (`ScreenCaptureProtocol`). Avisa mudanças pelo `PropertyChanged`, como o
/// `objectWillChange` do Mac: o view model registra a configuração nova no arquivo de métricas.
public interface ICapturaDeTela : INotifyPropertyChanged
{
    IReadOnlyList<DisplaySource> AvailableSources { get; }
    DisplaySource? SelectedSource { get; set; }
    bool IsRecording { get; }
    string? ErrorMessage { get; }
    VideoResolution Resolution { get; set; }
    int FrameRate { get; set; }
    /// O próprio AulaCast aparece na captura da tela inteira (desligado por padrão).
    bool MostrarOAulaCast { get; set; }
    IReadOnlyList<HiddenApp> AppsOcultos { get; }
    void OcultarApp(string appId, string nome);
    void MostrarApp(string appId);
    void EsquecerTodosOsAppsOcultos();

    IReceptorDeQuadros? FrameReceiver { get; set; }
    IObservadorDaCaptura? LifecycleObserver { get; set; }

    Task FetchAvailableSources();
    Task StartCapture();
    Task StopCapture();
}

/// Codificador JPEG da rota MJPEG (`VideoEncoderProtocol`). Saída: (jpeg, éQuadroChave).
public interface ICodificadorDeVideo
{
    Action<byte[], bool>? OutputReceiver { get; set; }
    void Encode(QuadroDeTela quadro);
}

/// Codificador H.264 da rota fMP4 (`H264FrameEncoder`). Entrega unidades de acesso ao empacotador.
public interface ICodificadorH264
{
    Action<H264AccessUnit>? OutputReceiver { get; set; }
    /// Pedido de fps; vale na sessão atual (sem cortar o vídeo) e nas próximas.
    int FramesPerSecond { get; set; }
    /// O que a sessão usa de fato; `null` sem sessão.
    (int Fps, int TaxaBps)? Aplicado { get; }
    void ForceNextKeyFrame();
    void Encode(QuadroDeTela quadro);
    /// Solta o quadro retido e o relógio (fim de sessão do empacotador).
    void Reset() { }
}

/// Anúncio do serviço na rede (Bonjour no Mac, `ServiceAdvertiserProtocol`).
public interface IAnuncioDeServico
{
    void StartAdvertising();
    void StopAdvertising();
}

/// Registro do nome `aulacast.local` (`HostnameAdvertisingProtocol`). `OnHostnameChange` traz o nome
/// confirmado, ou `null` quando ele se perde; pode chegar de outra thread.
public interface INomeNaRede
{
    Action<string?>? OnHostnameChange { get; set; }
    void Start(string ip);
    void Stop();
}

/// Impede o computador de dormir durante a transmissão (`SystemActivityProtocol`).
public interface IAtividadeDoSistema
{
    void BeginTransmission(string reason);
    void EndTransmission();
    bool IsHoldingActivity { get; }
}

/// Permissão de captura de tela (`ScreenRecordingPermissionProtocol`).
public interface IPermissaoDeTela
{
    bool IsGranted();
    void Request();
    /// Tenta de fato uma captura: a permissão pode já valer sem o sistema dizer.
    Task<bool> Probe();
}

/// Textos do aviso de permissão (`PermissaoDeTela`). No Windows o caminho é o das Configurações.
public static class PermissaoDeTela
{
    public const string MensagemNegada =
        "Autorize em Configurações > Privacidade e segurança > Captura de tela e reabra o app";
    public const string MensagemFalhaAoReabrir =
        "Não foi possível reabrir. Feche e abra o AulaCast manualmente.";
}

// Implementações neutras, para o que a plataforma não tem (e para os testes).

public sealed class SemAnuncio : IAnuncioDeServico
{
    public void StartAdvertising() { }
    public void StopAdvertising() { }
}

public sealed class SemCodificadorH264 : ICodificadorH264
{
    public Action<H264AccessUnit>? OutputReceiver { get; set; }
    public int FramesPerSecond { get; set; } = 30;
    public (int Fps, int TaxaBps)? Aplicado => null;
    public void ForceNextKeyFrame() { }
    public void Encode(QuadroDeTela quadro) { }
}

/// No Windows 10 (2004+) e 11 a captura de tela de um app desktop não pede permissão.
public sealed class PermissaoConcedida : IPermissaoDeTela
{
    public bool IsGranted() => true;
    public void Request() { }
    public Task<bool> Probe() => Task.FromResult(true);
}
