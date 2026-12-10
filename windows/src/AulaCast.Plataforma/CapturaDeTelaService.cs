using System.Runtime.InteropServices.WindowsRuntime;
using AulaCast.Core;
using Windows.Graphics;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Windows.Graphics.DirectX.Direct3D11;
using Windows.Graphics.Imaging;

namespace AulaCast.Plataforma;

/// Captura de tela do Windows (`ScreenCaptureService` do Mac), com o Windows.Graphics.Capture.
///
/// Igual ao Mac: troca de fonte e de qualidade ao vivo sem derrubar a sessão; a janela transmitida é
/// vigiada a cada 700 ms (minimizada ou fechada avisa "sumiu" e, ao voltar, "disponível de novo");
/// o próprio AulaCast sai da captura da tela inteira (afinidade de exibição), a menos que o anfitrião
/// o libere. Diferente do Mac (ADR-015): o Windows não tira da captura a janela de outro app, então a
/// parte visível de um app oculto vira preto na imagem do monitor.
public sealed class CapturaDeTelaService : Observavel, ICapturaDeTela, IDisposable
{
    private readonly HiddenAppsStore store;
    private readonly object trava = new();
    private IDirect3DDevice? dispositivo;

    private GraphicsCaptureItem? item;
    private Direct3D11CaptureFramePool? piscina;
    private GraphicsCaptureSession? sessao;
    private SizeInt32 tamanhoDaPiscina;
    private DisplaySource? fonteAtual;
    private Retangulo monitorAtual;
    private (int Largura, int Altura) saida;
    private TimeSpan ultimoEntregue = TimeSpan.MinValue;
    private int versaoDaSessao;
    private CancellationTokenSource? vigia;

    private List<Retangulo> tapar = new();
    private DateTime tapadoEm = DateTime.MinValue;

    public CapturaDeTelaService(HiddenAppsStore? store = null)
    {
        this.store = store ?? new HiddenAppsStore();
        var salvos = this.store.Carregar();
        escondidos = new HashSet<string>(salvos.Select(a => a.BundleID), StringComparer.OrdinalIgnoreCase);
        nomesDosApps = salvos.GroupBy(a => a.BundleID, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Last().Nome, StringComparer.OrdinalIgnoreCase);
    }

    /// O Windows sabe capturar? (Windows 10 1903 ou mais novo, com DWM.)
    public static bool Suportada
    {
        get { try { return GraphicsCaptureSession.IsSupported(); } catch { return false; } }
    }

    // MARK: Estado publicado

    private IReadOnlyList<DisplaySource> fontes = Array.Empty<DisplaySource>();
    public IReadOnlyList<DisplaySource> AvailableSources { get => fontes; private set => Definir(ref fontes, value); }

    private bool gravando;
    public bool IsRecording { get => gravando; private set => Definir(ref gravando, value); }

    private string? erro;
    public string? ErrorMessage { get => erro; private set => Definir(ref erro, value); }

    private DisplaySource? escolhida;
    /// Trocar no meio da transmissão vale na hora, sem parar a sessão.
    public DisplaySource? SelectedSource
    {
        get => escolhida;
        set
        {
            var antes = escolhida;
            if (!Definir(ref escolhida, value)) return;
            AtualizarAfinidade();
            if (IsRecording && antes?.Id != value?.Id) _ = TrocarFonte();
        }
    }

    private VideoResolution resolucao = VideoResolution.P720;
    public VideoResolution Resolution
    {
        get => resolucao;
        set { if (Definir(ref resolucao, value) && IsRecording) AplicarQualidade(); }
    }

    private int fps = 15;
    public int FrameRate
    {
        get => fps;
        set { if (Definir(ref fps, Math.Max(1, value)) && IsRecording) AplicarQualidade(); }
    }

    private bool mostrarOAulaCast;
    /// Por padrão o AulaCast fica fora da captura da tela inteira; ligado, aparece como app normal.
    public bool MostrarOAulaCast
    {
        get => mostrarOAulaCast;
        set
        {
            if (!Definir(ref mostrarOAulaCast, value)) return;
            AtualizarAfinidade();
            _ = FetchAvailableSources();
        }
    }

    // MARK: Apps ocultos

    private HashSet<string> escondidos;
    private Dictionary<string, string> nomesDosApps;

    public IReadOnlyList<HiddenApp> AppsOcultos =>
        HiddenAppsStore.Ordenados(escondidos.Select(id => new HiddenApp(id, nomesDosApps.GetValueOrDefault(id, id))));

    public void OcultarApp(string appId, string nome)
    {
        nomesDosApps[appId] = nome;
        if (escondidos.Add(appId)) AppsMudaram();
    }

    public void MostrarApp(string appId)
    {
        nomesDosApps.Remove(appId);
        if (escondidos.Remove(appId)) AppsMudaram();
    }

    public void EsquecerTodosOsAppsOcultos()
    {
        nomesDosApps.Clear();
        if (escondidos.Count == 0) return;
        escondidos = new(StringComparer.OrdinalIgnoreCase);
        AppsMudaram();
    }

    private void AppsMudaram()
    {
        store.Salvar(AppsOcultos);
        Avisar(nameof(AppsOcultos));
        lock (trava) tapadoEm = DateTime.MinValue;   // refaz na hora, sem esperar o próximo ciclo
    }

    // MARK: Ligações

    public IReceptorDeQuadros? FrameReceiver { get; set; }
    public IObservadorDaCaptura? LifecycleObserver { get; set; }

    /// Janelas do próprio AulaCast, para a afinidade de exibição (o app informa ao abrir cada uma).
    public Func<IEnumerable<IntPtr>> JanelasDoApp { get; set; } = () =>
        FontesDeCaptura.Janelas(incluirMinimizadas: true).Where(j => j.Pid == (uint)Environment.ProcessId).Select(j => j.Hwnd);

    /// Fica fora da captura quando o anfitrião não liberou, mas nunca quando a janela escolhida é a
    /// dele mesmo (senão os participantes veriam só preto).
    public void AtualizarAfinidade()
    {
        try
        {
            var propria = SelectedSource is { Type: CaptureSourceType.Window } f && JanelasDoApp().Any(h => h.ToInt64() == f.Handle);
            var afinidade = MostrarOAulaCast || propria ? Nativo.WDA_NONE : Nativo.WDA_EXCLUDEFROMCAPTURE;
            foreach (var h in JanelasDoApp()) Nativo.SetWindowDisplayAffinity(h, afinidade);
        }
        catch { /* sem janela ainda: o app chama de novo ao abrir */ }
    }

    // MARK: Fontes

    public Task FetchAvailableSources() => Task.Run(() =>
    {
        try
        {
            var lista = FontesDeCaptura.Listar();
            Despachante.NaTela(() =>
            {
                AvailableSources = lista;
                if (IsRecording) return;   // durante a transmissão a escolha não é mexida
                if (SelectedSource is not { } atual || lista.All(s => s.Id != atual.Id)) SelectedSource = lista.FirstOrDefault();
            });
        }
        catch
        {
            Despachante.NaTela(() => ErrorMessage = "Não foi possível listar as telas e janelas. Verifique a permissão de Gravação de Tela e toque em Atualizar.");
        }
    });

    // MARK: Início e fim

    public Task StartCapture()
    {
        lock (trava) if (sessao != null) return Task.CompletedTask;   // uma captura só
        if (SelectedSource is not { } fonte)
        {
            ErrorMessage = "Escolha uma tela ou janela para transmitir";
            return Task.CompletedTask;
        }
        try
        {
            Abrir(fonte);
            IsRecording = true;
            AtualizarAfinidade();
            Vigiar(fonte);
        }
        catch
        {
            Fechar();
            ErrorMessage = "Não foi possível começar a capturar a tela. Escolha a tela de novo e inicie a transmissão.";
        }
        return Task.CompletedTask;
    }

    public Task StopCapture()
    {
        lock (trava) if (sessao == null) return Task.CompletedTask;
        try { Fechar(); }
        catch
        {
            ErrorMessage = "Não foi possível encerrar a captura da tela. Feche o AulaCast e abra de novo se a tela continuar sendo capturada.";
        }
        vigia?.Cancel();
        vigia = null;
        IsRecording = false;
        return Task.CompletedTask;
    }

    private void Abrir(DisplaySource fonte)
    {
        dispositivo ??= Direct3D.CriarDispositivo();
        var novoItem = fonte.Type == CaptureSourceType.Display
            ? Direct3D.ItemDoMonitor(new IntPtr(fonte.Handle))
            : Direct3D.ItemDaJanela(new IntPtr(fonte.Handle));
        var tamanho = novoItem.Size;
        var novaPiscina = Direct3D11CaptureFramePool.CreateFreeThreaded(dispositivo, DirectXPixelFormat.B8G8R8A8UIntNormalized, 2, tamanho);
        var novaSessao = novaPiscina.CreateCaptureSession(novoItem);
        try { novaSessao.IsBorderRequired = false; } catch { /* Windows 10: a moldura amarela fica */ }

        lock (trava)
        {
            var versao = ++versaoDaSessao;
            item = novoItem;
            piscina = novaPiscina;
            sessao = novaSessao;
            tamanhoDaPiscina = tamanho;
            fonteAtual = fonte;
            monitorAtual = fonte.Type == CaptureSourceType.Display
                ? FontesDeCaptura.Monitores().FirstOrDefault(m => m.Hmonitor.ToInt64() == fonte.Handle).Retangulo
                : default;
            saida = Imagem.TamanhoDeSaida(tamanho.Width, tamanho.Height, Resolution.Width(), Resolution.Height());
            ultimoEntregue = TimeSpan.MinValue;
            tapadoEm = DateTime.MinValue;
            novaPiscina.FrameArrived += (p, _) => QuadroChegou(p, versao);
            novoItem.Closed += (_, _) => ItemFechou(versao);
        }
        novaSessao.StartCapture();
    }

    private void Fechar()
    {
        GraphicsCaptureSession? s; Direct3D11CaptureFramePool? p;
        lock (trava)
        {
            s = sessao; p = piscina;
            sessao = null; piscina = null; item = null; fonteAtual = null;
            versaoDaSessao++;
        }
        s?.Dispose();
        p?.Dispose();
    }

    // MARK: Trocas ao vivo

    /// Uma troca por vez, e só a última vale (o Mac aprendeu isso com cliques rápidos).
    private int trocas;
    private async Task TrocarFonte()
    {
        var minha = Interlocked.Increment(ref trocas);
        await Task.Yield();
        if (minha != trocas || !IsRecording || SelectedSource is not { } fonte) return;
        try
        {
            Fechar();
            Abrir(fonte);
            Vigiar(fonte);
            LifecycleObserver?.CaptureSourceIsAvailableAgain();
        }
        catch
        {
            RelatarErro("Não foi possível trocar a tela ou janela. Escolha outra e tente de novo.");
        }
    }

    /// Resolução e fps novos valem no próximo quadro; o tamanho de saída é refeito na hora.
    private void AplicarQualidade()
    {
        try
        {
            lock (trava)
            {
                saida = Imagem.TamanhoDeSaida(tamanhoDaPiscina.Width, tamanhoDaPiscina.Height, Resolution.Width(), Resolution.Height());
                ultimoEntregue = TimeSpan.MinValue;
            }
        }
        catch { RelatarErro("Não foi possível aplicar a qualidade. Tente de novo."); }
    }

    private void RelatarErro(string mensagem) => Despachante.NaTela(() =>
    {
        ErrorMessage = mensagem;
        if (IsRecording) LifecycleObserver?.CaptureDidReportError(mensagem);
    });

    // MARK: Vigia da janela

    /// Monitor não some; só janela é vigiada (minimizada ou fechada para de mandar quadros).
    private void Vigiar(DisplaySource fonte)
    {
        vigia?.Cancel();
        vigia = null;
        if (fonte.Type != CaptureSourceType.Window) return;
        var cts = new CancellationTokenSource();
        vigia = cts;
        var hwnd = new IntPtr(fonte.Handle);
        var nome = NomeDaFonte.Titulo(fonte);
        _ = Task.Run(async () =>
        {
            var sumiu = false;
            while (!cts.IsCancellationRequested)
            {
                try { await Task.Delay(700, cts.Token); } catch { return; }
                if (!IsRecording || SelectedSource?.Id != fonte.Id) return;
                var existe = FontesDeCaptura.JanelaExiste(hwnd);
                if (!existe && !sumiu) { sumiu = true; Despachante.NaTela(() => LifecycleObserver?.CaptureSourceDidDisappear(nome)); }
                else if (existe && sumiu) { sumiu = false; Despachante.NaTela(() => LifecycleObserver?.CaptureSourceIsAvailableAgain()); }
            }
        });
    }

    /// A janela transmitida foi fechada: a captura acaba, com o motivo que o anfitrião precisa ler.
    private void ItemFechou(int versao)
    {
        DisplaySource? fonte;
        lock (trava)
        {
            if (versao != versaoDaSessao) return;
            fonte = fonteAtual;
        }
        Despachante.NaTela(() =>
        {
            lock (trava) if (versao != versaoDaSessao) return;
            vigia?.Cancel();
            vigia = null;
            Fechar();
            var motivo = fonte is { Type: CaptureSourceType.Window }
                ? $"A janela “{NomeDaFonte.Titulo(fonte)}” foi fechada. Escolha outra tela ou janela e inicie a transmissão."
                : "A captura da tela parou. Escolha a tela de novo e inicie a transmissão.";
            ErrorMessage = "A transmissão foi interrompida. " + motivo;
            IsRecording = false;
            LifecycleObserver?.CaptureDidStopUnexpectedly(motivo);
        });
    }

    // MARK: Quadros

    private void QuadroChegou(Direct3D11CaptureFramePool p, int versao)
    {
        using var quadro = p.TryGetNextFrame();
        if (quadro == null) return;
        int largura, altura; (int L, int A) alvo; DisplaySource? fonte; Retangulo monitor;
        lock (trava)
        {
            if (versao != versaoDaSessao) return;
            // A janela mudou de tamanho: a piscina acompanha (a saída fica a mesma, como no Mac).
            if (quadro.ContentSize.Width != tamanhoDaPiscina.Width || quadro.ContentSize.Height != tamanhoDaPiscina.Height)
            {
                tamanhoDaPiscina = quadro.ContentSize;
                if (dispositivo != null && tamanhoDaPiscina.Width > 0 && tamanhoDaPiscina.Height > 0)
                    p.Recreate(dispositivo, DirectXPixelFormat.B8G8R8A8UIntNormalized, 2, tamanhoDaPiscina);
            }
            // No máximo `fps` quadros por segundo (o `minimumFrameInterval` do Mac).
            var intervalo = TimeSpan.FromSeconds(1.0 / Math.Max(1, fps));
            if (ultimoEntregue != TimeSpan.MinValue && quadro.SystemRelativeTime - ultimoEntregue < intervalo * 0.9) return;
            ultimoEntregue = quadro.SystemRelativeTime;
            largura = Math.Min(quadro.ContentSize.Width, quadro.Surface.Description.Width);
            altura = Math.Min(quadro.ContentSize.Height, quadro.Surface.Description.Height);
            alvo = saida;
            fonte = fonteAtual;
            monitor = monitorAtual;
        }
        if (largura < 2 || altura < 2) return;

        ImagemBGRA imagem;
        try
        {
            using var bitmap = SoftwareBitmap.CreateCopyFromSurfaceAsync(quadro.Surface, BitmapAlphaMode.Premultiplied).AsTask().GetAwaiter().GetResult();
            var bytes = new byte[bitmap.PixelWidth * bitmap.PixelHeight * 4];
            bitmap.CopyToBuffer(bytes.AsBuffer());
            imagem = new ImagemBGRA(bytes, largura, altura, bitmap.PixelWidth * 4);
        }
        catch { return; }   // um quadro perdido não derruba a aula

        if (fonte is { Type: CaptureSourceType.Display })
            Imagem.Tapar(imagem, Regioes.NaImagem(RegioesATapar(), monitor, imagem.Largura, imagem.Altura));
        var final = Imagem.Encaixar(imagem, alvo.L, alvo.A);
        FrameReceiver?.DidReceiveFrame(new QuadroDeTela(final.Largura, final.Altura, quadro.SystemRelativeTime, final));
    }

    /// O que se vê das janelas dos apps ocultos, refeito a cada 250 ms (apps abrindo e janelas se
    /// mexendo entram logo, como o "refazer o filtro" do Mac).
    private List<Retangulo> RegioesATapar()
    {
        lock (trava)
        {
            if (escondidos.Count == 0) return new();
            if ((DateTime.UtcNow - tapadoEm).TotalMilliseconds < 250) return tapar;
        }
        var ocultos = escondidos.ToHashSet(StringComparer.OrdinalIgnoreCase);
        List<Retangulo> novas;
        try
        {
            novas = Regioes.VisiveisDasOcultas(FontesDeCaptura.Janelas()
                .Select(j => (j.Moldura, j.Executavel.Length > 0 && ocultos.Contains(j.Executavel))));
        }
        catch { novas = new(); }
        lock (trava) { tapar = novas; tapadoEm = DateTime.UtcNow; }
        return novas;
    }

    public void Dispose()
    {
        vigia?.Cancel();
        Fechar();
        (dispositivo as IDisposable)?.Dispose();
    }
}
