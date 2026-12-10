using System.Text.Json;

namespace AulaCast.Core.Tests;

// MetricsRichTests.swift (contrato do navegador, medida por conexão, atribuição por IP), TestRunnerMain seção 32
// (StreamRates) e "Métricas: METRICS e METRICS_TABLE" (validação e teto). O arquivo da sessão fica em MetricsFileLoggerTests.
public class MetricasTests
{
    private static JsonElement? J(string json) => JsonDocument.Parse(json).RootElement.Clone();

    [Fact]
    public void ValidacaoELimiteDeFrequencia()
    {
        var relogio = DateTimeOffset.FromUnixTimeSeconds(1000).UtcDateTime;
        var livro = new StudentMetricsBook(() => relogio);
        Assert.True(livro.Registrar("a", J("""{"rota":"H.264","fps":30,"mbps":"2.5","dropped":3,"lagMs":200}""")));
        Assert.Equal(new StudentMetricsReport("H.264", 30, 2.5, 3, 200), livro.Relatorio("a"));
        relogio = relogio.AddSeconds(0.5);
        Assert.False(livro.Registrar("a", J("""{"rota":"MJPEG"}""")));
        relogio = relogio.AddSeconds(1);
        Assert.True(livro.Registrar("a", J("""{"rota":"MJPEG","fps":null}""")));
        Assert.Null(livro.Relatorio("a")!.Fps);
        relogio = relogio.AddSeconds(2);
        Assert.False(livro.Registrar("b", J("""{"rota":"VP9"}""")));
        Assert.False(livro.Registrar("b", J("""{"rota":"H.264","extra":1}""")));
        Assert.False(livro.Registrar("b", J("""{"rota":"H.264","fps":"abc"}""")));
        Assert.False(livro.Registrar("b", J("""{"rota":"H.264","fps":true}""")));
        Assert.False(livro.Registrar("b", J("""{"rota":"H.264","fps":"inf"}""")));
        Assert.False(livro.Registrar("b", null));
        Assert.True(livro.Registrar("b", J("""{"rota":"H.264","fps":99999,"mbps":-5,"dropped":-1,"lagMs":1e12}""")));
        Assert.Equal(new StudentMetricsReport("H.264", 240, 0, 0, 3_600_000), livro.Relatorio("b"));
        livro.Remover("a");
        Assert.Null(livro.Relatorio("a"));

        var muitos = new StudentMetricsBook(() => relogio);
        var nomes = new Dictionary<string, string>();
        for (var i = 0; i < StudentMetricsBook.MaxLinhas + 20; i++) { muitos.Registrar($"c{i}", J("""{"rota":"MJPEG"}""")); nomes[$"c{i}"] = $"Aluno {i}"; }
        Assert.Equal(StudentMetricsBook.MaxLinhas, muitos.Linhas(nomes).Count);
    }

    [Fact]
    public void ContratoDoNavegador()
    {
        var rel0 = DateTimeOffset.FromUnixTimeSeconds(5000).UtcDateTime;
        var b = new StudentMetricsBook(() => rel0);
        const string completo = "\"rota\":\"H.264\",\"fps\":30,\"mbps\":2,\"dropped\":1,\"droppedTotal\":5,\"lagMs\":90,\"rttMs\":12,\"bufferS\":0.3,\"playbackRate\":1.0,\"visivel\":true";
        const string conexao = "\"conexao\":{\"tipo\":\"4g\",\"downlinkMbps\":10.5,\"rttMs\":50}";
        Assert.True(b.Registrar("c", J("{" + completo + "," + conexao + "}")));
        var g = b.Relatorio("c")!;
        Assert.True(g.DroppedTotal == 5 && g.RttMs == 12 && g.BufferS == 0.3 && g.Visivel == true && g.Conexao == new StudentConnectionInfo("4g", 10.5, 50));
        rel0 = rel0.AddSeconds(2);
        Assert.False(b.Registrar("c", J("{" + completo + ",\"extra\":1}")));
        Assert.False(b.Registrar("c", J("{" + completo.Replace("\"visivel\":true", "\"visivel\":\"sim\"") + "}")));
        Assert.False(b.Registrar("c", J("{" + completo + ",\"conexao\":{\"tipo\":\"4g\",\"x\":1}}")));
        Assert.False(b.Registrar("c", J("{" + completo + ",\"conexao\":\"wifi\"}")));
        Assert.True(b.Registrar("c", J("""{"rota":"H.264","droppedTotal":1e15,"bufferS":99999,"playbackRate":-3}""")));
        var lim = b.Relatorio("c")!;
        Assert.True(lim.DroppedTotal == 1_000_000_000_000 && lim.BufferS == 3600 && lim.PlaybackRate == 0);
        rel0 = rel0.AddSeconds(2);
        Assert.True(b.Registrar("c", J("""{"rota":"MJPEG"}""")) && b.Relatorio("c")!.RttMs == null);

        var ua = new string('A', 5000);
        var amb = b.RegistrarAmbiente("c", J("{\"userAgent\":\"" + ua + "\",\"plataforma\":\"MacIntel\",\"telaLarg\":1440,\"telaAlt\":900,\"dpr\":2,\"idioma\":\"pt-BR\",\"conexao\":null}"));
        Assert.True(amb!.UserAgent!.Length == 200 && amb.TelaLarg == 1440 && amb.Dpr == 2 && amb.Conexao == null);
        Assert.Null(b.RegistrarAmbiente("c", J("""{"userAgent":"outro"}""")));
        Assert.Null(b.RegistrarAmbiente("d", J("""{"userAgent":"ok\u0007bell"}""")));
        Assert.Null(b.RegistrarAmbiente("d", J("""{"userAgent":"ok","segredo":"x"}""")));
        Assert.Equal(20_000, b.RegistrarAmbiente("d", J("""{"telaLarg":9e99}"""))!.TelaLarg);

        Assert.Null(StudentMetricsBook.ValidarEvento(J("""{"tipo":"hack","dados":{}}""")));
        Assert.Null(StudentMetricsBook.ValidarEvento(J("""{"tipo":"seek","dados":{"a":1,"b":2,"c":3,"d":4,"e":5,"f":6,"g":7}}""")));
        Assert.Null(StudentMetricsBook.ValidarEvento(J("""{"tipo":"seek","dados":{"a":{"x":1}}}""")));
        Assert.Null(StudentMetricsBook.ValidarEvento(J("""{"tipo":"seek","dados":{"a":"x\n"}}""")));
        Assert.Null(StudentMetricsBook.ValidarEvento(J("""{"tipo":"seek","dados":{"a":1e999}}""")));
        Assert.Null(StudentMetricsBook.ValidarEvento(J("""{"tipo":"seek","dados":{"chave com espaço":1}}""")));
        var longo = StudentMetricsBook.ValidarEvento(J("{\"tipo\":\"rota\",\"dados\":{\"motivo\":\"" + new string('m', 500) + "\",\"n\":3}}"));
        Assert.True(((string)longo!.Value.Dados["motivo"]).Length == 80 && (double)longo.Value.Dados["n"] == 3);
        Assert.Null(StudentMetricsBook.ValidarEvento(null));
        Assert.Null(StudentMetricsBook.ValidarEvento(J("""{"tipo":5}""")));

        var aceitos = 0;
        for (var i = 0; i < 12; i++) if (b.RegistrarEvento("c", J("""{"tipo":"quota","dados":{"n":1}}""")) != null) aceitos++;
        Assert.Equal(StudentMetricsBook.MaxEventosPorSegundo, aceitos);
        rel0 = rel0.AddSeconds(1.1);
        Assert.NotNull(b.RegistrarEvento("c", J("""{"tipo":"quota","dados":{"n":1}}""")));
        b.Remover("c");
        Assert.True(b.Ambiente("c") == null && b.Relatorio("c") == null);
    }

    [Fact]
    public void TaxasEntreFotografias()
    {
        var antes = new StreamSnapshot { QuadrosPublicados = 100, BytesEnviados = 5_000_000, QuadrosPorAluno = new() { [1] = 10, [2] = 20 } };
        var depois = new StreamSnapshot { QuadrosPublicados = 160, BytesEnviados = 6_250_000, QuadrosPorAluno = new() { [1] = 40, [2] = 30, [3] = 99 } };
        var t = StreamRates.Entre(antes, depois, 2)!;
        Assert.True(t.Alunos == 2 && t.FpsMedioPorAluno == 10 && t.FpsMinimoPorAluno == 5 && t.FpsDaTela == 30 && t.MegabitsPorSegundo == 5);
        var antesComSaida = new StreamSnapshot { QuadrosPublicados = 100, BytesEnviados = 5_000_000, QuadrosPorAluno = new() { [1] = 10, [2] = 20, [3] = 1 } };
        var depoisSemB = new StreamSnapshot { QuadrosPublicados = 160, BytesEnviados = 6_250_000, QuadrosPorAluno = new() { [1] = 40 } };
        var s = StreamRates.Entre(antesComSaida, depoisSemB, 2)!;
        Assert.True(s.Alunos == 1 && s.FpsMedioPorAluno == 15);
        Assert.Equal(10, StreamRates.Entre(new(), new StreamSnapshot { BytesEnviados = 1_250_000 }, 1)!.MegabitsPorSegundo);
        var vazio = StreamRates.Entre(new(), new(), 1)!;
        Assert.True(vazio.Alunos == 0 && vazio.FpsMedioPorAluno == 0 && vazio.FpsMinimoPorAluno == 0);
        Assert.Null(StreamRates.Entre(antes, depois, 0));
        Assert.Null(StreamRates.Entre(antes, depois, -1));
        var recuou = new StreamSnapshot { QuadrosPublicados = 5, BytesEnviados = 5, QuadrosPorAluno = new() { [1] = 1 } };
        var avancado = new StreamSnapshot { QuadrosPublicados = 10, BytesEnviados = 10, QuadrosPorAluno = new() { [1] = 2 } };
        var r = StreamRates.Entre(avancado, recuou, 1)!;
        Assert.True(r.Alunos == 0 && r.FpsDaTela == 0 && r.MegabitsPorSegundo == 0);
    }

    [Fact]
    public void MedidaPorConexaoEAtribuicao()
    {
        var antes = new StreamSnapshot { QuadrosPorAluno = new() { [1] = 0, [2] = 0, [3] = 10 }, BytesPorAluno = new() { [1] = 0, [2] = 0 } };
        var depois = new StreamSnapshot
        {
            QuadrosPorAluno = new() { [1] = 60, [2] = 40, [3] = 10 }, BytesPorAluno = new() { [1] = 1_250_000, [2] = 250_000 },
            EstourosPorAluno = new() { [2] = 3 }, IpPorAluno = new() { [1] = "10.0.0.1", [2] = "10.0.0.2", [3] = "10.0.0.3" },
        };
        antes.IpPorAluno = depois.IpPorAluno;
        var m = StreamAttribution.Medidas(antes, depois, 2).OrderBy(x => x.Ip, StringComparer.Ordinal).ToList();
        Assert.True(m.Count == 3 && m[0].Fps == 30 && Math.Abs(m[0].Mbps - 5) < 1e-9 && m[0].Quadros == 60);
        Assert.True(m[1].Estouros == 3 && m[2].Fps == 0);
        Assert.Empty(StreamAttribution.Medidas(antes, depois, 0));

        var conexoes = new[]
        {
            new MedidaDeConexao("10.0.0.1", 30, 2, 60, 0), new MedidaDeConexao("10.0.0.2", 20, 1, 40, 1), new MedidaDeConexao("10.0.0.2", 25, 2, 50, 0),
        };
        var l = StreamAttribution.Atribuir(new Dictionary<string, string> { ["a"] = "10.0.0.1", ["b"] = "10.0.0.2", ["c"] = "10.0.0.2", ["d"] = "10.0.0.9" }, conexoes);
        Assert.Equal(new MedidaDoServidor(30, 2, 60, 0, false), l["a"]);
        Assert.True(l["b"].Compartilhado && l["c"].Compartilhado && l["b"].Fps == 25 && l["b"].Mbps == 3 && l["b"].Quadros == 90 && l["b"].Estouros == 1);
        Assert.False(l.ContainsKey("d"));
    }
}
