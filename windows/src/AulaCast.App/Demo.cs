using System.ComponentModel;
using AulaCast.App.Interface;
using AulaCast.Core;
using Microsoft.UI.Dispatching;

namespace AulaCast.App;

/// Serviços de exemplo para as capturas do CI: o view model é o de verdade, e o servidor e a captura
/// são dublês sem rede nem tela. O estado de cada cena é montado pelas mesmas entradas que o servidor
/// usaria (os observadores do view model), como nos testes.
internal static class Demo
{
    /// O servidor da última cena montada (para simular downloads e envios).
    public static ServidorDeExemplo Servidor { get; private set; } = new();

    public static readonly DateTime Base = new(2026, 3, 9, 14, 0, 0, DateTimeKind.Local);

    public static (MainViewModel Vm, CapturaDeExemplo Captura) Servicos()
    {
        var captura = new CapturaDeExemplo();
        Servidor = new ServidorDeExemplo();
        var vm = new MainViewModel(captura, new CodificadorDeExemplo(), Servidor,
            systemActivity: new AtividadeDeExemplo(), hostnameService: new NomeDeExemplo());
        return (vm, captura);
    }

    public static Contexto Contexto(MainViewModel vm, ICapturaDeTela captura, DispatcherQueue fila, Preferencias prefs) => new()
    {
        Vm = vm,
        Captura = captura,
        Fila = fila,
        Preferencias = prefs,
        Estatico = true,
        // 12min34s de transmissão, sempre o mesmo número na captura.
        Agora = () => (vm.StreamStartedAt ?? Base).AddMinutes(12).AddSeconds(34),
        AppsAbertos = () => new[] { new HiddenApp("outlook.exe", "Outlook"), new HiddenApp("teams.exe", "Microsoft Teams") },
    };

    public static readonly (string Id, string Nome, string Ip)[] Participantes =
    {
        ("A1", "Ana Beatriz", "192.168.1.21"),
        ("B2", "Bruno Carvalho", "192.168.1.34"),
        ("C3", "Camila Duarte", "192.168.1.40"),
        ("D4", "Diego Ferreira", "192.168.1.52"),
        ("E5", "Eduarda Gomes", "192.168.1.63"),
    };

    /// Participantes conectados e identificados, como se tivessem passado pelo IDENTIFY.
    public static void Conectar(MainViewModel vm, int quantos = 5)
    {
        foreach (var (id, nome, ip) in Participantes.Take(quantos))
        {
            vm.DidClientConnect(new ConnectedClient { Id = id, Name = nome, IpAddress = ip, ConnectedAt = Base });
            vm.DidIdentifyStudent(id, nome);
            vm.DidReceiveEnvironment(id, "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/124.0 Safari/537.36");
            vm.DidChangeWatching(id, true);
        }
    }

    public static void Conversa(MainViewModel vm)
    {
        vm.DidReceiveChatMessage(new ChatMessage("Ana Beatriz", "Bom dia! Já dá para ver a tela") { Timestamp = Base.AddMinutes(2) });
        vm.DidReceiveChatMessage(new ChatMessage("Bruno Carvalho", "O link do material vai ficar disponível depois?") { Timestamp = Base.AddMinutes(5) });
        vm.SendProfMessage("Sim, vou deixar em Arquivos no fim da transmissão");
        vm.DidReceiveChatMessage(new ChatMessage("Camila Duarte", "Pode aumentar um pouco a letra do slide?") { Timestamp = Base.AddMinutes(9) });
    }

    /// Arquivos de exemplo de verdade (numa pasta temporária), compartilhados e com downloads.
    public static void Arquivos(MainViewModel vm)
    {
        var pasta = Path.Combine(Path.GetTempPath(), "AulaCastCapturas");
        Directory.CreateDirectory(pasta);
        var arquivos = new (string Nome, int Tamanho)[] { ("Apresentação de Introdução.pdf", 2_480_000), ("Lista de exercícios 3.docx", 86_000), ("Dados da pesquisa.xlsx", 412_000) };
        var caminhos = new List<string>();
        foreach (var (nome, tamanho) in arquivos)
        {
            var c = Path.Combine(pasta, nome);
            File.WriteAllBytes(c, new byte[tamanho]);
            caminhos.Add(c);
        }
        vm.ShareFiles(caminhos);
        var primeiro = vm.SharedFiles.FirstOrDefault(f => f.Name.EndsWith(".pdf"));
        if (primeiro != null) Servidor.OnFileDownloadUpdate?.Invoke(new FileDownloadStats(primeiro.Id, 0, 3));
    }

    public static void Recebidos()
    {
        var pasta = Path.Combine(Path.GetTempPath(), "AulaCastCapturas");
        Directory.CreateDirectory(pasta);
        Servidor.OnArquivoRecebido?.Invoke(new ArquivoRecebido("Trabalho final - Ana.pdf", "Ana Beatriz", Path.Combine(pasta, "a.pdf"), 1_830_000) { RecebidoEm = Base.AddMinutes(14) });
        Servidor.OnArquivoRecebido?.Invoke(new ArquivoRecebido("foto do quadro.jpg", "Diego Ferreira", Path.Combine(pasta, "b.jpg"), 642_000) { RecebidoEm = Base.AddMinutes(17) });
        Servidor.OnEnvioEmAndamento?.Invoke(new EnvioEmAndamento("E1", "Camila Duarte", "Relatório do grupo.docx", 4_200_000, 2_604_000, true));
    }

    /// Uma enquete encerrada e outra aberta, com votos de quem está na sala.
    public static string Enquetes(MainViewModel vm)
    {
        vm.AbrirEnquete("Qual tema revisamos na próxima transmissão?", new[] { "Funções", "Listas", "Dicionários" }, false, true);
        var primeira = vm.Enquetes.Atual!;
        Votar(vm, primeira, ("A1", 1), ("B2", 1), ("C3", 0), ("D4", 1));
        vm.EncerrarEnquete(primeira.Id);
        vm.AbrirEnquete("Qual linguagem vamos ver primeiro?", new[] { "Python", "JavaScript", "C#" }, false, false);
        var aberta = vm.Enquetes.Atual!;
        Votar(vm, aberta, ("A1", 0), ("B2", 0), ("C3", 2));
        return aberta.Id;
    }

    private static void Votar(MainViewModel vm, Enquete e, params (string Cliente, int Opcao)[] votos)
    {
        foreach (var (cliente, opcao) in votos) vm.DidReceivePollVote(cliente, e.Id, new[] { e.Opcoes[opcao].Id });
    }

    /// Jogo ligado na sala de espera, com uma mesa jogando e alguém na fila.
    public static void Jogo(MainViewModel vm)
    {
        vm.Jogo.DefinirLugares(4);
        vm.DefinirJogoHabilitado(true);
        foreach (var (id, _, _) in Participantes) vm.DidReceiveGameMessage(id, "GAME_JOIN", null, null);
        foreach (var (id, valor) in new[] { ("A1", 50), ("B2", 20), ("C3", 100), ("D4", 10) }) vm.DidReceiveGameMessage(id, "GAME_BET", valor, null);
    }

    /// Um "slide" de exemplo para o palco e as miniaturas.
    public static ImagemBGRA Slide(int largura = 1280, int altura = 800, uint cor = 0x0B57D0)
    {
        var img = ImagemBGRA.Vazia(largura, altura);
        byte r = (byte)(cor >> 16), g = (byte)(cor >> 8), b = (byte)cor;
        void Pintar(int x0, int y0, int x1, int y1, byte pr, byte pg, byte pb)
        {
            for (var y = Math.Max(0, y0); y < Math.Min(altura, y1); y++)
                for (var x = Math.Max(0, x0); x < Math.Min(largura, x1); x++)
                {
                    var i = y * img.Stride + x * 4;
                    img.Pixels[i] = pb; img.Pixels[i + 1] = pg; img.Pixels[i + 2] = pr; img.Pixels[i + 3] = 255;
                }
        }
        Pintar(0, 0, largura, altura, 0xF8, 0xF9, 0xFF);
        Pintar(0, 0, largura, altura * 22 / 100, r, g, b);
        Pintar(largura * 6 / 100, altura * 8 / 100, largura * 55 / 100, altura * 14 / 100, 0xFF, 0xFF, 0xFF);
        for (var i = 0; i < 4; i++)
            Pintar(largura * 6 / 100, altura * (32 + i * 12) / 100, largura * (80 - i * 12) / 100, altura * (36 + i * 12) / 100, 0xC4, 0xC7, 0xC5);
        Pintar(largura * 62 / 100, altura * 32 / 100, largura * 94 / 100, altura * 86 / 100, (byte)(r / 2 + 0x70), (byte)(g / 2 + 0x70), (byte)(b / 2 + 0x70));
        return img;
    }
}

internal sealed class CapturaDeExemplo : ICapturaDeTela
{
    public event PropertyChangedEventHandler? PropertyChanged;
    private void Mudou(string p) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(p));

    public IReadOnlyList<DisplaySource> AvailableSources { get; } = new[]
    {
        new DisplaySource("monitor:1", "Monitor 1", CaptureSourceType.Display, 1, Width: 1920, Height: 1080),
        new DisplaySource("monitor:2", "Monitor 2", CaptureSourceType.Display, 2, Width: 1920, Height: 1080),
        new DisplaySource("janela:3", "Apresentação de Introdução.pptx - PowerPoint", CaptureSourceType.Window, 3, "powerpnt.exe", 1600, 900),
        new DisplaySource("janela:4", "Documentação - Microsoft Edge", CaptureSourceType.Window, 4, "msedge.exe", 1600, 1000),
        new DisplaySource("janela:5", "Planilha de notas.xlsx - Excel", CaptureSourceType.Window, 5, "excel.exe", 1400, 900),
    };
    private DisplaySource? selecionada;
    public DisplaySource? SelectedSource { get => selecionada; set { selecionada = value; Mudou(nameof(SelectedSource)); } }
    public bool IsRecording { get; private set; }
    public string? ErrorMessage { get; set; }
    private VideoResolution resolucao = VideoResolution.P1080;
    public VideoResolution Resolution { get => resolucao; set { resolucao = value; Mudou(nameof(Resolution)); } }
    private int fps = 30;
    public int FrameRate { get => fps; set { fps = value; Mudou(nameof(FrameRate)); } }
    public bool MostrarOAulaCast { get; set; }
    private readonly Dictionary<string, string> ocultos = new() { ["outlook.exe"] = "Outlook" };
    public IReadOnlyList<HiddenApp> AppsOcultos => HiddenAppsStore.Ordenados(ocultos.Select(o => new HiddenApp(o.Key, o.Value)));
    public void OcultarApp(string appId, string nome) { ocultos[appId] = nome; Mudou(nameof(AppsOcultos)); }
    public void MostrarApp(string appId) { ocultos.Remove(appId); Mudou(nameof(AppsOcultos)); }
    public void EsquecerTodosOsAppsOcultos() { ocultos.Clear(); Mudou(nameof(AppsOcultos)); }
    public IReceptorDeQuadros? FrameReceiver { get; set; }
    public IObservadorDaCaptura? LifecycleObserver { get; set; }

    public CapturaDeExemplo() { selecionada = AvailableSources[2]; }

    public Task FetchAvailableSources() => Task.CompletedTask;
    /// A captura recusada como no Windows com a captura bloqueada (política da empresa): o recado de acesso negado.
    public bool Recusar { get; set; }
    public Task StartCapture()
    {
        if (Recusar) { ErrorMessage = PermissaoDeTela.MensagemNegada; return Task.CompletedTask; }
        IsRecording = true; Mudou(nameof(IsRecording)); return Task.CompletedTask;
    }
    public Task StopCapture() { IsRecording = false; Mudou(nameof(IsRecording)); return Task.CompletedTask; }
}

internal sealed class CodificadorDeExemplo : ICodificadorDeVideo
{
    public Action<byte[], bool>? OutputReceiver { get; set; }
    public void Encode(QuadroDeTela quadro) { }
}

internal sealed class AtividadeDeExemplo : IAtividadeDoSistema
{
    public bool IsHoldingActivity { get; private set; }
    public void BeginTransmission(string reason) => IsHoldingActivity = true;
    public void EndTransmission() => IsHoldingActivity = false;
}

internal sealed class NomeDeExemplo : INomeNaRede
{
    public Action<string?>? OnHostnameChange { get; set; }
    public void Start(string ip) => OnHostnameChange?.Invoke("aulacast.local");
    public void Stop() { }
}

internal sealed class ServidorDeExemplo : IServidorDeRede
{
    public bool IsRunning { get; private set; }
    public int Port { get; set; } = 80;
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

    public void Start() => IsRunning = true;
    public void Stop() => IsRunning = false;
    public void BroadcastFrame(byte[] jpeg) { }
    public void BroadcastVideoFragment(byte[] data, bool isInitSegment, bool isKeyFrame) { }
    public void BroadcastChatMessage(ChatMessage message) { }
    public void BroadcastControlMessage(string type, IReadOnlyDictionary<string, string>? payload = null) { }
    public void UpdateSharedFiles(IReadOnlyList<SharedFile> files) { }
    public void LowerHand(string clientId) { }
    public void UpdatePinnedMessage(string? text) { }
    public void ConfigurarSessaoDeMetricas(Dictionary<string, object?> contexto,
        Func<IReadOnlyDictionary<string, Dictionary<string, object>>>? tempos, Func<ConfigDeCaptura>? configuracao) { }
    public void RegistrarEventoDeSessao(string tipo, Dictionary<string, object?> dados) { }
    public void ReabrirSessaoDeMetricas() { }
    public void EncerrarTransmissao() { }
    public void PublishPolls(List<Dictionary<string, object?>> snapshots) { }
    public void SendPollMessage(string type, Dictionary<string, object?> payload, string? clientId) { }
    public void SendGameMessage(string type, Dictionary<string, object?> payload, string? clientId) { }
    public void ConfigurarRecebimento(bool ligado, long limiteBytes, string pasta) { }
}
