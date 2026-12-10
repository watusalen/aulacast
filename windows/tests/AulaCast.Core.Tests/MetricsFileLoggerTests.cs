using System.Text.Json;
using System.Text.RegularExpressions;

namespace AulaCast.Core.Tests;

// MetricsRichTests.swift (arquivo rico, blocos de configuração) e a parte de unidade do logger em TestRunnerMain
// ("Métricas": perda, truncamento, erro de disco). A sessão gravada pelo servidor fica nos testes de ponta a ponta.
public class MetricsFileLoggerTests : IDisposable
{
    private readonly string pasta = Path.Combine(Path.GetTempPath(), $"aulacast-ricas-{Guid.NewGuid()}");
    public void Dispose() { try { Directory.Delete(pasta, true); } catch { } }

    private static List<JsonElement> Ler(string arquivo) =>
        File.ReadAllText(arquivo).Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => JsonDocument.Parse(l).RootElement.Clone()).ToList();
    private static string Tipo(JsonElement e) => e.GetProperty("tipo").GetString()!;
    private static double N(JsonElement e, string k) => e.GetProperty(k).GetDouble();

    [Fact]
    public void ArquivoRico()
    {
        var conexoes = new[] { new MedidaDeConexao("10.0.0.1", 30, 2, 60, 0) };
        var srv = StreamAttribution.Atribuir(new Dictionary<string, string> { ["a"] = "10.0.0.1" }, conexoes)["a"];
        var rel = new StudentMetricsReport("H.264", 29, 2, 1, 120, 7, 15, 0.4, 1.02, true);
        var linhaPlana = MetricsFileLogger.LinhaDeAluno("Ana", rel, 1.5, srv);
        Assert.Equal(new HashSet<string> { "nome", "rota", "fps", "mbps", "dropped", "droppedTotal", "lagMs", "rttMs", "bufferS", "playbackRate",
            "visivel", "reportadoHa", "srvFps", "srvMbps", "srvQuadros", "srvEstouros", "srvCompartilhado" }, linhaPlana.Keys.ToHashSet());
        var semDados = MetricsFileLogger.LinhaDeAluno("Bia", null, null, null);
        Assert.True(semDados["fps"] == null && semDados["srvFps"] == null);

        var relogio = DateTimeOffset.FromUnixTimeSeconds(2_000_000).UtcDateTime;
        var log = new MetricsFileLogger(pasta, 4_000, () => relogio);
        log.Iniciar(8181, contexto: new Dictionary<string, object?> { ["modeloPC"] = "PC-Teste", ["nucleos"] = 8 });
        relogio = relogio.AddSeconds(2);
        log.RegistrarAmostra(1, 1, 0, 30, 24, 24, 3, 0, 1, 1000, 12.5, 80, false,
            wifi: new Dictionary<string, object?> { ["rssi"] = -60, ["ruido"] = -90, ["taxaTxMbps"] = 300.0, ["canal"] = 36 }, linhasDeAluno: new[] { linhaPlana });
        for (var i = 0; i < 200; i++) log.Registrar("seek", new Dictionary<string, object?> { ["nome"] = "Ana", ["i"] = i });
        log.Encerrar(new Dictionary<string, Dictionary<string, object>> { ["Ana"] = new() { ["naAulaS"] = 100.0, ["aVistaS"] = 90.0, ["aVistaPct"] = 90.0, ["saidas"] = 1, ["maiorTrechoS"] = 60.0 } });

        var texto = File.ReadAllText(log.Arquivo!);
        var objs = Ler(log.Arquivo!);
        Assert.Equal(texto.Split('\n', StringSplitOptions.RemoveEmptyEntries).Length, objs.Count);
        Assert.Equal("legenda", Tipo(objs[0]));
        var leg = objs[0];
        Assert.True(leg.GetProperty("esquema").GetInt32() == 1 && leg.GetProperty("campos").TryGetProperty("aluno", out _)
            && leg.GetProperty("graficos").GetArrayLength() == 9 && leg.GetProperty("promptSugerido").GetString()!.Contains("pandas"));
        Assert.All(objs, o => Assert.True(o.GetProperty("tSeg").ValueKind == JsonValueKind.Number && o.GetProperty("t").ValueKind == JsonValueKind.String));
        Assert.True(Tipo(objs[1]) == "inicio" && objs[1].GetProperty("modeloPC").GetString() == "PC-Teste" && objs[1].GetProperty("porta").GetInt32() == 8181);
        var am = objs.First(o => Tipo(o) == "amostra");
        Assert.True(N(am, "tSeg") == 2 && N(am, "cpuPct") == 12.5 && N(am, "memMB") == 80 && N(am, "bytesTotais") == 1000
            && !am.GetProperty("pausada").GetBoolean() && am.GetProperty("wifi").GetProperty("rssi").GetInt32() == -60 && N(am, "aVista") == 1);
        Assert.True(Math.Abs(N(am, "perdaEstimadaPct") - 20) < 1e-9);
        Assert.Contains(objs, o => Tipo(o) == "aluno" && o.GetProperty("nome").GetString() == "Ana" && N(o, "rttMs") == 15);
        Assert.Single(objs, o => Tipo(o) == "truncado");
        Assert.True(objs.Count(o => Tipo(o) == "seek") < 200);
        var fim = objs[^1];
        var ana = fim.GetProperty("alunos").EnumerateArray().First(a => a.GetProperty("nome").GetString() == "Ana");
        Assert.True(Tipo(fim) == "fim" && N(fim, "picoAlunos") == 1 && N(ana, "aVistaPct") == 90 && N(ana, "fpsMedio") == 29 && N(ana, "quadrosDescartados") == 7);
        Assert.Equal(64 * 1024 * 1024, MetricsFileLogger.LimitePadraoBytes);
        Assert.True(N(am, "blocoConfig") == 1 && am.GetProperty("resolucao").ValueKind == JsonValueKind.Null && am.GetProperty("fonte").ValueKind == JsonValueKind.Null);
        // Acentos sem escape, como o Mac.
        Assert.Contains("Sessão do AulaCast", texto);
    }

    [Fact]
    public void BlocosDeConfiguracao()
    {
        var rc = DateTimeOffset.FromUnixTimeSeconds(4_000_000).UtcDateTime;
        var lc = new MetricsFileLogger(Path.Combine(pasta, "cfg"), agora: () => rc);
        lc.Iniciar(8182);
        var c720 = new ConfigDeCaptura("720p", 30, 1_600_000, "monitor");
        var c1080 = new ConfigDeCaptura("1080p", 30, 2_500_000, "monitor");
        void Amostra(ConfigDeCaptura cfg, int alunos, double mbps, double media, double minimo, double cpu, double mem, int est, int ped, int lag)
        {
            var l = MetricsFileLogger.LinhaDeAluno("Ana", new StudentMetricsReport("H.264", media, 1, 0, lag), 1, null);
            lc.RegistrarAmostra(alunos, alunos, 0, 30, media, minimo, mbps, est, ped, cpuPct: cpu, memMB: mem, config: cfg, linhasDeAluno: new[] { l });
        }
        rc = rc.AddSeconds(2); Amostra(c720, 2, 4, 30, 28, 10, 100, 0, 1, 100);
        rc = rc.AddSeconds(2); Amostra(c720, 4, 8, 24, 20, 20, 120, 1, 2, 200);
        rc = rc.AddSeconds(2); Amostra(c1080, 2, 10, 15, 10, 40, 200, 4, 5, 400);
        rc = rc.AddSeconds(2); Amostra(c1080, 2, 14, 15, 12, 60, 220, 6, 8, 600);
        lc.Encerrar();
        var o = Ler(lc.Arquivo!);
        var am = o.Where(x => Tipo(x) == "amostra").ToList();
        var al = o.Where(x => Tipo(x) == "aluno").ToList();
        Assert.Equal(new[] { 1, 1, 2, 2 }, am.Select(x => (int)N(x, "blocoConfig")));
        Assert.Equal(new[] { 1, 1, 2, 2 }, al.Select(x => (int)N(x, "blocoConfig")));
        Assert.True(am[0].GetProperty("resolucao").GetString() == "720p" && am[2].GetProperty("resolucao").GetString() == "1080p" && N(am[2], "taxaAlvoBps") == 2_500_000
            && al[3].GetProperty("resolucao").GetString() == "1080p" && N(al[3], "fpsAlvo") == 30 && al[0].GetProperty("fonte").GetString() == "monitor");
        var pc = o[^1].GetProperty("porConfiguracao").EnumerateArray().ToList();
        Assert.True(pc.Count == 2 && pc[0].GetProperty("resolucao").GetString() == "720p");
        Assert.True(N(pc[0], "duracaoS") == 2 && N(pc[1], "duracaoS") == 4 && N(pc[0], "amostras") == 2);
        Assert.True(N(pc[0], "alunosMedio") == 3 && N(pc[0], "mbpsMedioTotal") == 6 && N(pc[0], "mbpsMedioPorAluno") == 2 && N(pc[0], "fpsMedio") == 27
            && N(pc[0], "fpsMinimoMedio") == 24 && N(pc[0], "lagMsMedio") == 150 && N(pc[0], "cpuMedioPct") == 15 && N(pc[0], "memMBMedio") == 110);
        Assert.True(Math.Abs(N(pc[0], "perdaMediaPct") - 10) < 1e-9 && N(pc[0], "estourosDeFila") == 1 && N(pc[0], "pedidosDeQuadroChave") == 2);
        Assert.True(N(pc[1], "alunosMedio") == 2 && N(pc[1], "mbpsMedioTotal") == 12 && N(pc[1], "mbpsMedioPorAluno") == 6 && N(pc[1], "lagMsMedio") == 500
            && N(pc[1], "cpuMedioPct") == 50 && N(pc[1], "perdaMediaPct") == 50 && N(pc[1], "estourosDeFila") == 5 && N(pc[1], "pedidosDeQuadroChave") == 6);
    }

    [Fact]
    public void TemposDoLedgerEConfigSemAlunos()
    {
        var t0 = DateTimeOffset.FromUnixTimeSeconds(3_000_000).UtcDateTime;
        var livro = new AttendanceLedger(() => t0);
        livro.SetAccruing(true, t0);
        livro.Connected("x", "10.1.1.1", true, t0);
        livro.Identified("x", "Caio", t0);
        t0 = t0.AddSeconds(100);
        var tempos = livro.TemposPorNome(t0)["Caio"];
        Assert.True((double)tempos["naAulaS"] == 100 && (double)tempos["aVistaS"] == 100 && (double)tempos["aVistaPct"] == 100);

        var rs = DateTimeOffset.FromUnixTimeSeconds(6_000_000).UtcDateTime;
        var ls = new MetricsFileLogger(Path.Combine(pasta, "sem"), agora: () => rs);
        ls.Iniciar(8183);
        var cA = new ConfigDeCaptura("720p", 15, 1_200_000, "monitor", 15);
        var cC = new ConfigDeCaptura("1080p", 30, 2_500_000, "monitor", 15);
        void A(ConfigDeCaptura c) => ls.RegistrarAmostra(1, 1, 0, 30, 30, 30, 2, 0, 0, config: c,
            linhasDeAluno: new[] { MetricsFileLogger.LinhaDeAluno("Ana", null, null, null) });
        rs = rs.AddSeconds(2); A(cA);
        ls.Registrar("config", new Dictionary<string, object?> { ["resolucaoDe"] = "720p", ["resolucaoPara"] = "1080p" });
        ls.Registrar("config", new Dictionary<string, object?> { ["fpsDe"] = 15, ["fpsPara"] = 30 });
        rs = rs.AddSeconds(2); A(cC);
        rs = rs.AddSeconds(2); A(cC);
        ls.Encerrar();
        var o = Ler(ls.Arquivo!);
        Assert.Equal(new[] { 1, 3, 3 }, o.Where(x => Tipo(x) == "amostra").Select(x => (int)N(x, "blocoConfig")));
        Assert.Equal(new[] { 1, 3, 3 }, o.Where(x => Tipo(x) == "aluno").Select(x => (int)N(x, "blocoConfig")));
    }

    [Fact]
    public void PerdaTruncamentoEErroDeDisco()
    {
        Assert.True(Math.Abs(MetricsFileLogger.PerdaEstimadaPct(30, 24)!.Value - 20) < 1e-9);
        Assert.Null(MetricsFileLogger.PerdaEstimadaPct(0, 0));
        Assert.Equal(0, MetricsFileLogger.PerdaEstimadaPct(30, 45));
        Assert.Equal(100, MetricsFileLogger.PerdaEstimadaPct(30, -30));

        var curto = new MetricsFileLogger(Path.Combine(pasta, "trunc"), 300);
        curto.Iniciar(1);
        for (var i = 0; i < 20; i++) curto.RegistrarEvento("entrada", $"Aluno {i}");
        curto.Encerrar();
        Assert.Matches(new Regex(@"^sessao-\d{8}-\d{6}-\d{3}(-\d+)?\.jsonl$"), Path.GetFileName(curto.Arquivo!));
        var linhas = File.ReadAllLines(curto.Arquivo!);
        Assert.Single(linhas, l => l.Contains("\"tipo\":\"truncado\""));
        Assert.True(linhas.Count(l => l.Contains("entrada")) < 20);

        var comum = Path.Combine(pasta, "arquivo");
        Directory.CreateDirectory(pasta);
        File.WriteAllText(comum, "x");
        var semAcesso = new MetricsFileLogger(Path.Combine(comum, "x", "y"));
        semAcesso.Iniciar(1);
        semAcesso.RegistrarEvento("entrada", "Ana");
        semAcesso.Encerrar();
        Assert.Null(semAcesso.Arquivo);
    }
}
