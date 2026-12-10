using System.Text;

namespace AulaCast.Core.Tests;

// EnqueteTests.swift (validação, votos, fio, CSV, fusão, espaçador) e EnquetesRealizadasTests.swift.
// As partes do servidor e do MainViewModel ficam nos testes de ponta a ponta e de orquestração.
public class EnqueteTests
{
    private static readonly string[] Ops = { "Swift", "JS", "C" };

    private static ErroDaEnquete? Erro(EnqueteManagerService m, string p, IEnumerable<string> o)
    {
        var r = m.Abrir(p, o, false, false);
        return r.Ok ? null : r.Erro;
    }

    [Fact]
    public void ValidacaoAoAbrir()
    {
        var m = new EnqueteManagerService();
        Assert.Equal(ErroDaEnquete.SemPergunta, Erro(m, "   ", Ops));
        Assert.Equal(ErroDaEnquete.PoucasOpcoes, Erro(m, "Q", new[] { "Só uma" }));
        Assert.Equal(ErroDaEnquete.PoucasOpcoes, Erro(m, "Q", new[] { "A", "  ", "" }));
        Assert.Equal(ErroDaEnquete.MuitasOpcoes, Erro(m, "Q", Enumerable.Range(1, 7).Select(i => $"o{i}")));
        Assert.Equal(ErroDaEnquete.PerguntaLonga, Erro(m, new string('x', 141), Ops));
        Assert.Equal(ErroDaEnquete.OpcaoLonga, Erro(m, "Q", new[] { "A", new string('y', 61) }));
        Assert.Equal(ErroDaEnquete.OpcoesRepetidas, Erro(m, "Q", new[] { "Sim", " sim " }));
        Assert.True(m.Atual == null && m.Historico.Count == 0);
        var limite = Enumerable.Range(1, 6).Select(i => new string((char)(96 + i), 60));
        var r = m.Abrir(new string('x', 140), limite, false, false);
        Assert.True(r.Ok);
        Assert.True(r.Valor!.Pergunta.Length == 140 && r.Valor.Opcoes.Count == 6);
        Assert.True(r.Valor.Percentual(0) == 0 && r.Valor.Votantes == 0);
        // Grafemas, não unidades UTF-16: 140 emojis cabem.
        Assert.True(new EnqueteManagerService().Abrir(string.Concat(Enumerable.Repeat("👍🏽", 140)), Ops, false, false).Ok);
    }

    [Fact]
    public void VariasAbertasEVotos()
    {
        var m = new EnqueteManagerService();
        var r = m.Abrir("  Qual?  ", new[] { " A ", "", "B" }, false, false).Valor!;
        Assert.Equal("Qual?", r.Pergunta);
        Assert.Equal(new[] { "A", "B" }, r.Opcoes.Select(o => o.Texto));
        Assert.Equal(new[] { "o0", "o1" }, r.Opcoes.Select(o => o.Id));

        var primeira = m.Atual!;
        var segunda = m.Abrir("Outra?", Ops, true, true).Valor!;
        Assert.True(m.Abertas.Count == 2 && m.Abertas.All(e => e.Estado == EstadoDaEnquete.Aberta) && m.Abertas[0].Pergunta == "Outra?");
        Assert.True(m.Atual!.Pergunta == "Outra?" && m.Historico.Count == 2 && m.Historico.All(e => e.Aberta));
        var v = m.Votar("p", "Ana", primeira.Id, new[] { "o0" });
        Assert.True(v.Valor!.Votantes == 1 && m.Abertas.First(e => e.Id == segunda.Id).Votantes == 0);
        Assert.Equal(VotoRecusado.EnqueteDiferente, m.Votar("p", "Ana", "id-inexistente", new[] { "o0" }).Erro);
        Assert.True(m.Encerrar(primeira.Id)!.Estado == EstadoDaEnquete.Encerrada && m.Abertas.Count == 1 && m.Abertas[0].Id == segunda.Id);
        Assert.Equal(VotoRecusado.SemEnqueteAberta, m.Votar("q", "Bia", primeira.Id, new[] { "o0" }).Erro);
        Assert.Null(m.Encerrar(primeira.Id));

        var t = new EnqueteManagerService();
        for (var i = 1; i <= EnqueteManagerService.MaxAbertas; i++) t.Abrir($"Q{i}", Ops, false, false);
        Assert.Equal(ErroDaEnquete.MuitasAbertas, t.Abrir("Extra", Ops, false, false).Erro);
        Assert.Equal(EnqueteManagerService.MaxAbertas, t.ParaConexao.Count);

        Resultado<Enquete, VotoRecusado> Voto(string pessoa, params string[] ids) => m.Votar(pessoa, pessoa, segunda.Id, ids);
        Assert.Equal(VotoRecusado.QuantidadeInvalida, Voto("a").Erro);
        Assert.Equal(VotoRecusado.OpcaoInvalida, Voto("a", "o9").Erro);
        Assert.Equal(VotoRecusado.QuantidadeInvalida, Voto("a", "o0", "o0").Erro);
        Assert.Equal(1, Voto("a", "o0", "o2").Valor!.Votantes);
        Assert.Equal(2, Voto("b", "o0", "o1", "o2").Valor!.Votantes);
        Assert.Equal(new[] { "o0", "o2" }, m.Atual!.Votos["a"]);
        var trocado = Voto("a", "o1").Valor!;
        Assert.Equal(2, trocado.Votantes);
        Assert.Equal(new Dictionary<string, int> { ["o0"] = 1, ["o1"] = 2, ["o2"] = 1 }, trocado.Totais);
        Voto("c", "o0");
        var e = m.Atual!;
        Assert.True(e.Votantes == 3 && e.Percentual(e.Totais["o0"]) == 67 && e.Percentual(e.Totais["o2"]) == 33);
        m.EncerrarTodas();
        Assert.Equal(VotoRecusado.SemEnqueteAberta, Voto("d", "o0").Erro);
        Assert.Equal(3, m.Atual!.Votantes);
    }

    [Fact]
    public void FioNuncaLevaVoto()
    {
        var m = new EnqueteManagerService();
        var r = m.Abrir("Q", Ops, false, false).Valor!;
        Assert.Equal(VotoRecusado.QuantidadeInvalida, m.Votar("a", "Ana", r.Id, new[] { "o0", "o1" }).Erro);
        Assert.True(m.Votar("a", "Ana", r.Id, new[] { "o1" }).Ok);
        var e = m.Atual!;
        Assert.False(e.PayloadDeAbertura.ContainsKey("votes") || e.PayloadDeAbertura.ContainsKey("totals"));
        Assert.False(e.SnapshotParaConexao.ContainsKey("totals"));
        Assert.Equal("open", e.SnapshotParaConexao["state"]);
        Assert.False(e.PayloadDeResultado.ContainsKey("mine") || e.SnapshotParaConexao.ContainsKey("mine") || e.PayloadDeAbertura.ContainsKey("mine"));
        m.EncerrarTodas();
        Assert.Equal(1, ((Dictionary<string, int>)m.Atual!.SnapshotParaConexao["totals"]!)["o1"]);
        var entregues = m.RetirarParaSalvar();
        Assert.True(entregues.Count == 1 && m.Historico.Count == 0 && m.Atual != null);
    }

    [Fact]
    public void Csv()
    {
        var m = new EnqueteManagerService();
        var a = m.Abrir("=Cuidado; \"aspas\"", new[] { "Sim", "Não" }, false, false).Valor!;
        foreach (var (p, n, o) in new[] { ("1", "Bia", "o0"), ("2", "ana", "o0"), ("3", "Caio", "o1"), ("4", "Davi", "o0"), ("5", "Eva", "o1") })
            m.Votar(p, n, a.Id, new[] { o });
        var b = m.Abrir("Anônima?", new[] { "X", "Y" }, true, true).Valor!;
        m.Votar("1", "Segredo", b.Id, new[] { "o0", "o1" });
        m.EncerrarTodas();
        var dados = EnqueteCSV.Gerar(m.Historico);
        var texto = Encoding.UTF8.GetString(dados);
        var linhas = texto.Split("\r\n");
        Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, dados[..3]);
        Assert.Equal("﻿Enquete;Tipo;Votos anônimos;Opção;Votos;Percentual;Quem votou", linhas[0]);
        Assert.True(linhas.Length == 6 && linhas[^1] == "");
        Assert.Equal("\"'=Cuidado; \"\"aspas\"\"\";Escolha única;Não;Sim;3;60%;ana / Bia / Davi", linhas[1]);
        Assert.EndsWith(";Não;2;40%;Caio / Eva", linhas[2]);
        Assert.Equal("Anônima?;Múltipla escolha;Sim;X;1;100%;", linhas[3]);
        Assert.Equal("Anônima?;Múltipla escolha;Sim;Y;1;100%;", linhas[4]);
        Assert.DoesNotContain("Segredo", texto);

        var pasta = Path.Combine(Path.GetTempPath(), $"enquetes-{Guid.NewGuid()}");
        try
        {
            var fim = DateTimeOffset.FromUnixTimeSeconds(1_772_460_000).UtcDateTime;
            var r1 = (ResultadoDasEnquetes.Salvas)EnqueteWriter.Salvar(m.Historico.ToList(), fim, pasta, TimeZoneInfo.Utc);
            var r2 = (ResultadoDasEnquetes.Salvas)EnqueteWriter.Salvar(m.Historico.ToList(), fim, pasta, TimeZoneInfo.Utc);
            Assert.True(Path.GetFileName(r1.Arquivo).StartsWith("enquetes-2026-") && r1.Arquivo.EndsWith(".csv") && r1.Enquetes == 2);
            Assert.True(r1.Arquivo != r2.Arquivo && r2.Arquivo.EndsWith("-2.csv"));
            Assert.IsType<ResultadoDasEnquetes.Vazia>(EnqueteWriter.Salvar(Array.Empty<Enquete>(), fim, pasta));
            Assert.Equal("Enquetes", Path.GetFileName(PastasDoApp.Enquetes));
        }
        finally { try { Directory.Delete(pasta, true); } catch { } }
    }

    [Fact]
    public void FusaoNaoDeixaVotoOrfao()
    {
        var ledger = new AttendanceLedger();
        var m = new EnqueteManagerService(ledger.IdAtual);
        ledger.Connected("c1", "10.0.0.1"); ledger.Identified("c1", "Ana");
        ledger.Connected("c2", "10.0.0.2"); ledger.Identified("c2", "Xis");
        var ana = ledger.PessoaId("c1")!; var xis = ledger.PessoaId("c2")!;
        var r = m.Abrir("Q", Ops, false, false).Valor!;
        m.Votar(ana, "Ana", r.Id, new[] { "o0" });
        m.Votar(xis, "Xis", r.Id, new[] { "o1" });
        Assert.True(m.Atual!.Votantes == 2 && ledger.IdAtual(xis) == xis);
        ledger.Disconnected("c1");
        ledger.Identified("c2", "Ana");
        Assert.True(ledger.IdAtual(xis) == ana && ledger.IdAtual(ana) == ana && ledger.IdAtual("desconhecido") == "desconhecido");
        m.ConsolidarVotos();
        Assert.Equal(1, m.Atual!.Votantes);
        Assert.Equal(new[] { "o1" }, m.Atual.Votos[ana]);
        Assert.Equal(new Dictionary<string, int> { ["o0"] = 0, ["o1"] = 1, ["o2"] = 0 }, m.Atual.Totais);
        Assert.True(!m.Atual.Nomes.ContainsKey(xis) && m.Atual.Nomes[ana] == "Xis");
    }

    [Fact]
    public void Espacador()
    {
        var esp = new EspacadorDeEnvio(1);
        var t = DateTimeOffset.FromUnixTimeSeconds(1000).UtcDateTime;
        var agendados = new List<(double, Action)>();
        var enviados = new List<int>();
        esp.Agora = () => t;
        esp.Agendar = (s, a) => agendados.Add((s, a));
        Assert.True(esp.Pedir(() => enviados.Add(1)) && enviados.SequenceEqual(new[] { 1 }));
        Assert.True(!esp.Pedir(() => enviados.Add(2)) && enviados.Count == 1 && agendados.Count == 1 && agendados[0].Item1 == 1);
        t = t.AddSeconds(0.3);
        esp.Pedir(() => enviados.Add(3));
        Assert.Single(agendados);
        t = t.AddSeconds(0.7);
        agendados[0].Item2();
        Assert.Equal(new[] { 1, 3 }, enviados);
        esp.Pedir(() => enviados.Add(4));
        esp.Reiniciar();
        agendados[^1].Item2();
        Assert.Equal(new[] { 1, 3 }, enviados);
        t = t.AddSeconds(5);
        Assert.True(esp.Pedir(() => enviados.Add(5)));
    }

    [Fact]
    public void Realizadas()
    {
        var m = new EnqueteManagerService();
        Assert.Empty(m.Realizadas);
        m.Abrir("Primeira", new[] { "A", "B" }, false, false, "p1");
        Assert.True(m.Realizadas.Select(e => e.Id).SequenceEqual(new[] { "p1" }) && m.Realizadas[0].Aberta);
        m.Votar("x", "Ana", "p1", new[] { "o0" });
        Assert.Equal(1, m.Realizadas[0].Votantes);
        m.Abrir("Segunda", new[] { "C", "D" }, true, true, "p2");
        Assert.Equal(new[] { "p2", "p1" }, m.Realizadas.Select(e => e.Id));
        Assert.True(m.Realizadas[0].Aberta && m.Realizadas[1].Aberta);
        m.EncerrarTodas();
        m.RetirarParaSalvar();
        Assert.Equal(2, m.Realizadas.Count);
        for (var i = 0; i < EnqueteManagerService.MaxRealizadas + 5; i++)
        {
            m.Abrir($"Q{i}", new[] { "A", "B" }, false, false, $"n{i}");
            m.EncerrarTodas();
        }
        Assert.Equal(EnqueteManagerService.MaxRealizadas, m.Realizadas.Count);
        Assert.Equal($"n{EnqueteManagerService.MaxRealizadas + 4}", m.Realizadas[0].Id);
    }

    [Fact]
    public void TurmaPorPessoa()
    {
        var l = new AttendanceLedger();
        var antes = DateTime.Now.AddSeconds(-1000);
        void Entrar(string id, string nome, DateTime t)
        {
            l.Connected(id, $"10.0.0.{Encoding.UTF8.GetBytes(nome).Sum(b => b) % 250}", at: t);
            l.Identified(id, nome, t);
        }
        Entrar("a", "Ana", antes); Entrar("b", "Bruno", antes); Entrar("c1", "Carla", antes); Entrar("d", "Diego", antes);
        l.Disconnected("d", antes.AddSeconds(100));
        var t = new EnqueteManagerService();
        t.Abrir("Turma", new[] { "A", "B" }, false, false, "t1");
        t.Votar(l.PessoaId("a")!, "Ana", "t1", new[] { "o0" });
        l.Disconnected("b");
        foreach (var id in new[] { "c1", "c2", "c3" })
        {
            l.Disconnected(id);
            Entrar(id == "c1" ? "c2" : id == "c2" ? "c3" : "c4", "Carla", DateTime.Now);
        }
        var turma = t.Atual!.Turma(l.Todos());
        var faltaram = turma.NaoVotaram.Select(r => r.Nome!).ToHashSet();
        Assert.Equal(1, turma.Votaram);
        Assert.Equal(new HashSet<string> { "Bruno", "Carla" }, faltaram);
        Assert.Equal(3, turma.Total);
        l.Disconnected("a");
        var depois = t.Atual!.Turma(l.Todos());
        Assert.True(depois.Votaram == 1 && depois.Total == 3);
    }
}
