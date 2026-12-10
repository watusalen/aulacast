using System.Globalization;

namespace AulaCast.Core;

/// Configuração da captura no instante da amostra; nulo = desconhecido.
public sealed record ConfigDeCaptura(string? Resolucao = null, int? FpsAlvo = null, int? TaxaAlvoBps = null, string? Fonte = null, int? FpsEncoder = null)
{
    internal bool MesmoBlocoQue(ConfigDeCaptura o) => Resolucao == o.Resolucao && FpsAlvo == o.FpsAlvo && Fonte == o.Fonte;
}

/// A configuração atual, para o servidor ler de outra thread.
public sealed class CaixaDeConfiguracao
{
    private volatile ConfigDeCaptura valor = new();
    public void Definir(ConfigDeCaptura novo) => valor = novo;
    public ConfigDeCaptura Ler() => valor;
}

/// Grava a sessão em `Documentos\AulaCast\Metricas\sessao-AAAAMMDD-HHmmss-mmm.jsonl` (`MetricsFileLogger`, ADR-006).
/// Nunca derruba o chamador; limite de bytes por arquivo, com uma linha `truncado` no fim.
public sealed partial class MetricsFileLogger
{
    public const int LimitePadraoBytes = 64 * 1024 * 1024;
    public const int VersaoDoEsquema = 1;
    internal const int MaxAlunosNoResumo = 500;
    public static string DiretorioPadrao => PastasDoApp.Metricas;

    public int LimiteBytes { get; }
    public string? Arquivo { get; private set; }

    private readonly string diretorio;
    private readonly Func<DateTime> agora;
    private readonly object trava = new();
    private FileStream? handle;
    private long escritos;
    private bool truncado, avisouErro;
    private DateTime? inicio;
    private int picoAlunos;

    private sealed class Acumulado
    {
        public int Amostras, NFps, NMbps, DroppedTotal;
        public double SomaFps, MinFps = double.PositiveInfinity, SomaMbps;
    }
    private readonly Dictionary<string, Acumulado> porAluno = new();

    private sealed class Bloco
    {
        public required ConfigDeCaptura Config; public int Id;
        public double Duracao, SomaAlunos, SomaMbpsTotal, SomaMbpsPorAluno, SomaFps, SomaMinFps, SomaLag, SomaPerda, SomaCpu, SomaMem;
        public int Amostras, NMbpsPorAluno, NLag, NPerda, EstourosBase, PedidosBase, EstourosFim, PedidosFim;
    }
    private readonly List<Bloco> blocos = new();
    private int contadorDeBloco = 1;
    private bool mudancaPendente;
    private DateTime? ultimaAmostra;

    public MetricsFileLogger(string? diretorio = null, int limiteBytes = LimitePadraoBytes, Func<DateTime>? agora = null)
    {
        this.diretorio = diretorio ?? DiretorioPadrao;
        LimiteBytes = limiteBytes;
        this.agora = agora ?? (() => DateTime.Now);
    }

    public void Iniciar(int porta, string? resolucao = null, int? fps = null, IReadOnlyDictionary<string, object?>? contexto = null)
    {
        lock (trava)
        {
            var t = agora();
            inicio = t;
            try
            {
                Directory.CreateDirectory(diretorio);
                var f = t.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture);
                var caminho = Path.Combine(diretorio, $"sessao-{f}.jsonl");
                for (var n = 2; File.Exists(caminho); n++) caminho = Path.Combine(diretorio, $"sessao-{f}-{n}.jsonl");
                handle = new FileStream(caminho, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
                Arquivo = caminho;
            }
            catch (Exception e) { Avisar(e); return; }
            Escrever(Linha("legenda", Legenda(), t), contaNoLimite: false);
            var dados = new Dictionary<string, object?> { ["porta"] = porta };
            if (resolucao != null) dados["resolucao"] = resolucao;
            if (fps != null) dados["fps"] = fps;
            if (contexto != null) foreach (var (k, v) in contexto) dados[k] = v;
            Escrever(Linha("inicio", dados, t));
        }
    }

    public void Encerrar(IReadOnlyDictionary<string, Dictionary<string, object>>? tempos = null)
    {
        tempos ??= new Dictionary<string, Dictionary<string, object>>();
        lock (trava)
        {
            if (inicio is not { } ini) return;
            var t = agora();
            var nomes = porAluno.Keys.Union(tempos.Keys).OrderBy(n => n, StringComparer.Ordinal).Take(MaxAlunosNoResumo).ToList();
            var resumo = nomes.Select(nome =>
            {
                var r = new Dictionary<string, object?> { ["nome"] = nome };
                if (porAluno.TryGetValue(nome, out var a))
                {
                    r["fpsMedio"] = a.NFps > 0 ? a.SomaFps / a.NFps : null;
                    r["fpsMinimo"] = a.NFps > 0 ? a.MinFps : null;
                    r["mbpsMedio"] = a.NMbps > 0 ? a.SomaMbps / a.NMbps : null;
                    r["quadrosDescartados"] = a.DroppedTotal;
                }
                if (tempos.TryGetValue(nome, out var tp)) foreach (var (k, v) in tp) r[k] = v;
                return r;
            }).ToList();
            Escrever(Linha("fim", new Dictionary<string, object?>
            {
                ["duracaoS"] = (int)(t - ini).TotalSeconds, ["picoAlunos"] = picoAlunos, ["alunos"] = resumo,
                ["porConfiguracao"] = ResumoPorConfiguracao(),
            }, t), ignorandoLimite: true);
            try { handle?.Dispose(); } catch { }
            handle = null;
            inicio = null;
        }
    }

    public void Registrar(string tipo, IReadOnlyDictionary<string, object?>? dados = null)
    {
        lock (trava)
        {
            if (tipo == "config") { contadorDeBloco++; mudancaPendente = true; }
            Escrever(Linha(tipo, dados?.ToDictionary(kv => kv.Key, kv => kv.Value) ?? new(), agora()));
        }
    }

    public void RegistrarEvento(string tipo, string nome) => Registrar(tipo, new Dictionary<string, object?> { ["nome"] = nome });

    public void RegistrarAmostra(int alunos, int h264, int mjpeg, double telaFps, double mediaFps, double minFps, double mbpsTotal,
        int estourosDeFila, int pedidosDeQuadroChave, long bytesTotais = 0, double cpuPct = 0, double memMB = 0, bool pausada = false,
        int? aVista = null, IReadOnlyDictionary<string, object?>? wifi = null, ConfigDeCaptura? config = null,
        IReadOnlyList<Dictionary<string, object?>>? linhasDeAluno = null)
    {
        config ??= new();
        linhasDeAluno ??= Array.Empty<Dictionary<string, object?>>();
        lock (trava)
        {
            var t = agora();
            picoAlunos = Math.Max(picoAlunos, Math.Max(alunos, linhasDeAluno.Count));
            var vistos = aVista ?? linhasDeAluno.Count(l => l.GetValueOrDefault("visivel") is true);
            var perda = PerdaEstimadaPct(telaFps, mediaFps);
            var lags = linhasDeAluno.Select(l => l.GetValueOrDefault("lagMs")).Where(v => v is int or double or long).Select(Convert.ToDouble).ToList();
            var bloco = SomarNoBloco(config, t, alunos, mbpsTotal, mediaFps, minFps, perda, cpuPct, memMB, estourosDeFila, pedidosDeQuadroChave, lags);
            var campos = new Dictionary<string, object?>
            {
                ["blocoConfig"] = bloco, ["resolucao"] = config.Resolucao, ["fpsAlvo"] = config.FpsAlvo,
                ["taxaAlvoBps"] = config.TaxaAlvoBps, ["fonte"] = config.Fonte, ["fpsEncoder"] = config.FpsEncoder,
            };
            var amostra = new Dictionary<string, object?>(campos)
            {
                ["alunos"] = alunos, ["aVista"] = vistos, ["h264"] = h264, ["mjpeg"] = mjpeg, ["telaFps"] = telaFps, ["mediaFps"] = mediaFps,
                ["minFps"] = minFps, ["mbpsTotal"] = mbpsTotal, ["perdaEstimadaPct"] = perda, ["estourosDeFila"] = estourosDeFila,
                ["pedidosDeQuadroChave"] = pedidosDeQuadroChave, ["bytesTotais"] = bytesTotais, ["cpuPct"] = cpuPct, ["memMB"] = memMB,
                ["pausada"] = pausada, ["wifi"] = wifi,
            };
            Escrever(Linha("amostra", amostra, t));
            foreach (var l in linhasDeAluno)
            {
                Acumular(l);
                var linha = new Dictionary<string, object?>(l);
                foreach (var (k, v) in campos) linha.TryAdd(k, v);
                Escrever(Linha("aluno", linha, t));
            }
        }
    }

    private int SomarNoBloco(ConfigDeCaptura config, DateTime t, int alunos, double mbpsTotal, double mediaFps, double minFps, double? perda,
        double cpu, double mem, int estouros, int pedidos, List<double> lags)
    {
        var mudou = blocos.Count > 0 && !blocos[^1].Config.MesmoBlocoQue(config);
        if (mudou && !mudancaPendente) contadorDeBloco++;
        if (blocos.Count == 0 || mudou || mudancaPendente)
        {
            mudancaPendente = false;
            blocos.Add(new Bloco
            {
                Config = config, Id = contadorDeBloco,
                EstourosBase = blocos.Count > 0 ? blocos[^1].EstourosFim : 0, PedidosBase = blocos.Count > 0 ? blocos[^1].PedidosFim : 0,
            });
        }
        var dt = ultimaAmostra is { } u ? Math.Min(Math.Max(0, (t - u).TotalSeconds), 10) : 0;
        ultimaAmostra = t;
        var b = blocos[^1];
        b.Duracao += dt; b.Amostras++;
        b.SomaAlunos += alunos; b.SomaMbpsTotal += mbpsTotal;
        if (alunos > 0) { b.SomaMbpsPorAluno += mbpsTotal / alunos; b.NMbpsPorAluno++; }
        b.SomaFps += mediaFps; b.SomaMinFps += minFps;
        foreach (var l in lags) { b.SomaLag += l; b.NLag++; }
        if (perda is { } p) { b.SomaPerda += p; b.NPerda++; }
        b.SomaCpu += cpu; b.SomaMem += mem;
        b.EstourosFim = estouros; b.PedidosFim = pedidos;
        return b.Id;
    }

    private List<Dictionary<string, object?>> ResumoPorConfiguracao() => blocos.Select(b =>
    {
        static object? Media(double soma, int n) => n > 0 ? soma / n : null;
        return new Dictionary<string, object?>
        {
            ["blocoConfig"] = b.Id, ["resolucao"] = b.Config.Resolucao, ["fpsAlvo"] = b.Config.FpsAlvo, ["fpsEncoder"] = b.Config.FpsEncoder,
            ["taxaAlvoBps"] = b.Config.TaxaAlvoBps, ["fonte"] = b.Config.Fonte, ["duracaoS"] = b.Duracao, ["amostras"] = b.Amostras,
            ["alunosMedio"] = Media(b.SomaAlunos, b.Amostras), ["mbpsMedioTotal"] = Media(b.SomaMbpsTotal, b.Amostras),
            ["mbpsMedioPorAluno"] = Media(b.SomaMbpsPorAluno, b.NMbpsPorAluno), ["fpsMedio"] = Media(b.SomaFps, b.Amostras),
            ["fpsMinimoMedio"] = Media(b.SomaMinFps, b.Amostras), ["lagMsMedio"] = Media(b.SomaLag, b.NLag),
            ["perdaMediaPct"] = Media(b.SomaPerda, b.NPerda), ["cpuMedioPct"] = Media(b.SomaCpu, b.Amostras),
            ["memMBMedio"] = Media(b.SomaMem, b.Amostras),
            ["estourosDeFila"] = b.EstourosFim - b.EstourosBase, ["pedidosDeQuadroChave"] = b.PedidosFim - b.PedidosBase,
        };
    }).ToList();

    /// Linha `aluno` plana: o navegador (nulo se não reportou) mais o servidor pelo IP (`srv*`).
    public static Dictionary<string, object?> LinhaDeAluno(string nome, StudentMetricsReport? r, double? reportadoHa, MedidaDoServidor? srv) => new()
    {
        ["nome"] = nome, ["rota"] = r?.Rota, ["fps"] = r?.Fps, ["mbps"] = r?.Mbps, ["dropped"] = r?.Dropped,
        ["droppedTotal"] = r?.DroppedTotal, ["lagMs"] = r?.LagMs, ["rttMs"] = r?.RttMs, ["bufferS"] = r?.BufferS,
        ["playbackRate"] = r?.PlaybackRate, ["visivel"] = r?.Visivel, ["reportadoHa"] = reportadoHa,
        ["srvFps"] = srv?.Fps, ["srvMbps"] = srv?.Mbps, ["srvQuadros"] = srv?.Quadros, ["srvEstouros"] = srv?.Estouros,
        ["srvCompartilhado"] = srv?.Compartilhado,
    };

    public static double? PerdaEstimadaPct(double telaFps, double mediaFps)
    {
        if (!(telaFps > 0) || !double.IsFinite(telaFps) || !double.IsFinite(mediaFps)) return null;
        return Math.Min(Math.Max((1 - mediaFps / telaFps) * 100, 0), 100);
    }

    private void Acumular(Dictionary<string, object?> l)
    {
        if (l.GetValueOrDefault("nome") is not string nome) return;
        if (!porAluno.TryGetValue(nome, out var a))
        {
            if (porAluno.Count >= MaxAlunosNoResumo) return;
            porAluno[nome] = a = new Acumulado();
        }
        a.Amostras++;
        if (l.GetValueOrDefault("fps") is double fps) { a.SomaFps += fps; a.NFps++; a.MinFps = Math.Min(a.MinFps, fps); }
        if (l.GetValueOrDefault("mbps") is double mbps) { a.SomaMbps += mbps; a.NMbps++; }
        if (l.GetValueOrDefault("droppedTotal") is long d) a.DroppedTotal = Math.Max(a.DroppedTotal, (int)Math.Min(d, int.MaxValue));
        else if (l.GetValueOrDefault("droppedTotal") is int di) a.DroppedTotal = Math.Max(a.DroppedTotal, di);
    }

    private Dictionary<string, object?> Linha(string tipo, Dictionary<string, object?> dados, DateTime t)
    {
        dados["tipo"] = tipo;
        dados["t"] = Iso(t);
        var seg = (t - (inicio ?? t)).TotalSeconds;
        dados["tSeg"] = Math.Round(seg * 1000, MidpointRounding.AwayFromZero) / 1000;
        return dados;
    }

    private void Escrever(Dictionary<string, object?> objeto, bool ignorandoLimite = false, bool contaNoLimite = true)
    {
        if (handle is not { } h || (truncado && !ignorandoLimite)) return;
        byte[] dados;
        try { dados = Json.Bytes(objeto).Append((byte)0x0A).ToArray(); } catch { return; }
        if (!ignorandoLimite && contaNoLimite && escritos + dados.Length > LimiteBytes)
        {
            truncado = true;
            var aviso = Json.Bytes(Linha("truncado", new() { ["limiteBytes"] = LimiteBytes }, agora())).Append((byte)0x0A).ToArray();
            Gravar(aviso, h, false);
            return;
        }
        Gravar(dados, h, contaNoLimite);
    }

    private void Gravar(byte[] dados, FileStream h, bool contar)
    {
        try
        {
            h.Write(dados);
            h.Flush(true);
            if (contar) escritos += dados.Length;
        }
        catch (Exception e)
        {
            Avisar(e);
            try { h.Dispose(); } catch { }
            handle = null;
        }
    }

    private void Avisar(Exception e)
    {
        if (avisouErro) return;
        avisouErro = true;
        Console.WriteLine($"[Métricas] Não foi possível gravar o arquivo da sessão: {e.Message}");
    }

    /// ISO 8601 em UTC, como o `ISO8601DateFormatter` do Mac ("2023-11-14T22:13:20Z").
    private static string Iso(DateTime d) =>
        (d.Kind == DateTimeKind.Utc ? d : d.ToUniversalTime()).ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
}
