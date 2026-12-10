namespace AulaCast.Core;

/// Parâmetros de uma sessão do motor H.264 (Baseline, sem B-frames, baixa latência).
public readonly record struct ConfiguracaoH264(int Largura, int Altura, int Fps, int TaxaMediaBps, int TetoEmBytes, int IntervaloChaveQuadros);

/// Uma unidade de acesso saída do motor, em Annex B. Quadro-chave traz SPS e PPS na frente.
public readonly record struct SaidaH264(byte[] AnnexB, bool EhChave, TimeSpan Tempo);

/// O codificador de verdade (Media Foundation no Windows). Chamado sempre da mesma thread.
public interface IMotorH264 : IDisposable
{
    void Abrir(ConfiguracaoH264 config);
    /// Atualiza fps e taxa na sessão aberta, sem recriá-la (nada de init novo nem corte no vídeo).
    void AtualizarTaxa(ConfiguracaoH264 config);
    /// Codifica um quadro NV12; devolve o que já saiu (pode ser nada no aquecimento).
    IReadOnlyList<SaidaH264> Codificar(byte[] nv12, TimeSpan tempo, bool forcarChave);
}

/// Codificador H.264 da rota fMP4 (`H264FrameEncoder` do Mac), sem depender do Windows:
/// - no máximo 2 quadros em voo; o excedente é descartado (o atraso não cresce);
/// - pedido de quadro-chave para quem entra: se a tela estiver parada, re-codifica o último quadro
///   como IDR depois de 60 ms (um quadro real nesse meio-tempo já atende o pedido);
/// - tempo sempre crescente; a sessão é refeita quando o tamanho muda; fps novo vale na hora, no lugar.
public sealed class CodificadorH264 : ICodificadorH264, IDisposable
{
    public const int MaxQuadrosEmVoo = 2;
    public static readonly TimeSpan EsperaDoReenvio = TimeSpan.FromMilliseconds(60);

    private readonly Func<IMotorH264> criarMotor;
    private readonly object trava = new();
    private readonly Queue<Action> fila = new();
    private readonly Thread? trabalhador;
    private readonly bool sincrono;
    private bool encerrado;

    private IMotorH264? motor;
    private (int L, int A)? dimensoes;
    private int emVoo;
    private bool forcarChave;
    private ImagemBGRA? ultimo;
    private TimeSpan? ultimoTempo;
    private int fpsPedido = 30;
    private int fpsDaSessao = 30;
    private int? taxaDaSessao;

    /// Quem agenda o reenvio do quadro retido (padrão: `Task.Delay`). Os testes trocam.
    public Action<TimeSpan, Action> Agendar { get; set; } = (t, a) => _ = Task.Delay(t).ContinueWith(_ => a());

    /// `sincrono`: executa na thread de quem chama (testes). Normal: uma thread só para o motor.
    public CodificadorH264(Func<IMotorH264> criarMotor, bool sincrono = false)
    {
        this.criarMotor = criarMotor;
        this.sincrono = sincrono;
        if (sincrono) return;
        trabalhador = new Thread(Laco) { IsBackground = true, Name = "AulaCast H.264", Priority = ThreadPriority.AboveNormal };
        trabalhador.Start();
    }

    public Action<H264AccessUnit>? OutputReceiver { get; set; }
    /// Chamado quando o motor falha (para o log); a transmissão segue pelo MJPEG.
    public Action<Exception>? OnFalha { get; set; }

    public int FramesPerSecond
    {
        get { lock (trava) return fpsPedido; }
        set
        {
            lock (trava)
            {
                if (value == fpsPedido) return;
                fpsPedido = value;
                if (dimensoes is not { } d || taxaDaSessao is null) return;
                fpsDaSessao = Math.Max(1, value);
                taxaDaSessao = Configuracao(d.L, d.A, value).TaxaMediaBps;
            }
            Enfileirar(AplicarTaxa);
        }
    }

    public (int Fps, int TaxaBps)? Aplicado
    {
        get { lock (trava) return taxaDaSessao is { } t ? (fpsDaSessao, t) : null; }
    }

    public static ConfiguracaoH264 Configuracao(int largura, int altura, int fps)
    {
        var (media, teto, gop) = ParametrosDoCodificador.ParametrosDeTaxa(largura, altura, fps);
        return new ConfiguracaoH264(largura, altura, Math.Max(1, fps), media, teto, gop);
    }

    public void ForceNextKeyFrame()
    {
        bool temRetido;
        lock (trava)
        {
            forcarChave = true;
            temRetido = ultimo != null;
        }
        if (temRetido) Agendar(EsperaDoReenvio, () => Enfileirar(ReenviarSePendente));
    }

    public void Reset()
    {
        lock (trava)
        {
            ultimo = null;
            ultimoTempo = null;
            forcarChave = false;
        }
    }

    public void Encode(QuadroDeTela quadro)
    {
        if (quadro.Superficie is not ImagemBGRA img) return;
        Submeter(img, quadro.Tempo, retem: true);
    }

    private void ReenviarSePendente()
    {
        ImagemBGRA? img; TimeSpan anterior;
        lock (trava)
        {
            if (!forcarChave || ultimo == null || ultimoTempo is not { } t) return;
            img = ultimo; anterior = t;
        }
        Submeter(img, anterior + TimeSpan.FromMilliseconds(1), retem: false);
    }

    private void Submeter(ImagemBGRA img, TimeSpan tempoBruto, bool retem)
    {
        bool chave; TimeSpan tempo;
        lock (trava)
        {
            if (retem) ultimo = img;
            if (emVoo >= MaxQuadrosEmVoo) return;
            emVoo++;
            chave = forcarChave;
            forcarChave = false;
            tempo = ultimoTempo is { } a && tempoBruto <= a ? a + TimeSpan.FromMilliseconds(1) : tempoBruto;
            ultimoTempo = tempo;
        }
        Enfileirar(() => Codificar(img, tempo, chave));
    }

    private void Codificar(ImagemBGRA img, TimeSpan tempo, bool chave)
    {
        try
        {
            var m = SessaoValida(img.Largura, img.Altura);
            if (m == null) { DevolverPedido(chave); return; }
            IReadOnlyList<SaidaH264> saidas;
            try { saidas = m.Codificar(Imagem.ParaNV12(img), tempo, chave); }
            catch (Exception e) { DevolverPedido(chave); Derrubar(); OnFalha?.Invoke(e); return; }
            int fps;
            lock (trava) fps = fpsDaSessao;
            foreach (var s in saidas)
                OutputReceiver?.Invoke(new H264AccessUnit(s.AnnexB, s.Tempo, s.EhChave, img.Largura, img.Altura, fps));
        }
        finally
        {
            lock (trava) emVoo = Math.Max(0, emVoo - 1);
        }
    }

    private void DevolverPedido(bool chave)
    {
        if (chave) lock (trava) forcarChave = true;
    }

    /// Abre o motor no primeiro quadro e o refaz se o tamanho mudou (qualidade trocada ao vivo).
    private IMotorH264? SessaoValida(int largura, int altura)
    {
        lock (trava) if (motor != null && dimensoes == (largura, altura)) return motor;
        Derrubar();
        int fps;
        lock (trava) fps = Math.Max(1, fpsPedido);
        var config = Configuracao(largura, altura, fps);
        IMotorH264 novo;
        try
        {
            novo = criarMotor();
            novo.Abrir(config);
        }
        catch (Exception e) { OnFalha?.Invoke(e); return null; }
        lock (trava)
        {
            motor = novo;
            dimensoes = (largura, altura);
            fpsDaSessao = config.Fps;
            taxaDaSessao = config.TaxaMediaBps;
        }
        return novo;
    }

    private void AplicarTaxa()
    {
        IMotorH264? m; ConfiguracaoH264 config;
        lock (trava)
        {
            if (motor == null || dimensoes is not { } d) return;
            m = motor;
            config = Configuracao(d.L, d.A, fpsPedido);
        }
        try { m.AtualizarTaxa(config); } catch (Exception e) { OnFalha?.Invoke(e); return; }
        lock (trava) { fpsDaSessao = config.Fps; taxaDaSessao = config.TaxaMediaBps; }
    }

    private void Derrubar()
    {
        IMotorH264? m;
        lock (trava) { m = motor; motor = null; dimensoes = null; }
        try { m?.Dispose(); } catch { }
    }

    // MARK: Fila de uma thread só

    private void Enfileirar(Action a)
    {
        if (sincrono) { a(); return; }
        lock (fila)
        {
            if (encerrado) return;
            fila.Enqueue(a);
            Monitor.Pulse(fila);
        }
    }

    private void Laco()
    {
        while (true)
        {
            Action a;
            lock (fila)
            {
                while (fila.Count == 0 && !encerrado) Monitor.Wait(fila);
                if (encerrado) break;
                a = fila.Dequeue();
            }
            try { a(); } catch (Exception e) { OnFalha?.Invoke(e); }
        }
        Derrubar();
    }

    public void Dispose()
    {
        lock (fila) { encerrado = true; Monitor.Pulse(fila); }
        if (sincrono) Derrubar();
    }
}
