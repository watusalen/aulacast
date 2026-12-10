using System.Text;

namespace AulaCast.Core.Tests;

// ListaPorPessoaTests.swift, ConexoesPorPessoaTests.swift (parte do ledger) e PerfilChamadaTests.swift (ledger, CSV
// e escritor). A parte do MainViewModel fica em OrquestracaoTests.
public class PresencaTests
{
    private static readonly DateTime T0 = DateTimeOffset.FromUnixTimeSeconds(1_700_000_000).UtcDateTime;
    private static DateTime Depois(double s) => T0.AddSeconds(s);
    private const string UaSafari = "Mozilla/5.0 (Macintosh; Intel Mac OS X 10_15_7) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/17.2 Safari/605.1.15";
    private const string UaChrome = "Mozilla/5.0 (Macintosh; Intel Mac OS X 10_15_7) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0.0.0 Safari/537.36";

    private static ConnectedClient C(string id, string nome, string ip, bool vendo = true, double? mao = null, bool ident = true) =>
        new(nome, ip, id, ident, vendo, mao.HasValue ? T0.AddSeconds(mao.Value) : null, T0);

    [Fact]
    public void ListaUmaLinhaPorPessoa()
    {
        var l = new AttendanceLedger(() => T0);
        void Conectar(string id, string ip, string nome) { l.Connected(id, ip, at: T0); l.Identified(id, nome, Depois(1)); }
        Conectar("a1", "10.0.0.1", "Ana"); Conectar("b1", "10.0.0.2", "Bia"); Conectar("a2", "10.0.0.1", "Ana");
        Func<string, string?> pid = l.PessoaId;

        var linhas = Agrupamento.AgruparPorPessoa(new[] { C("a1", "Ana", "10.0.0.1", vendo: false), C("b1", "Bia", "10.0.0.2"),
            C("a2", "Ana", "10.0.0.1"), C("x", "Aluno-1.2", "10.0.0.9", ident: false) }, pid);
        Assert.Equal(2, linhas.Count);
        Assert.Equal(new[] { "a1", "a2" }, linhas[0].ConexoesIds);
        Assert.True(linhas[0].AVista);
        Assert.Equal(new[] { "Ana", "Bia" }, linhas.Select(x => x.Nome));

        var semVista = Agrupamento.AgruparPorPessoa(new[] { C("a1", "Ana", "10.0.0.1", vendo: false), C("a2", "Ana", "10.0.0.1", vendo: false) }, pid);
        Assert.True(semVista.Count == 1 && !semVista[0].AVista);

        var comMao = Agrupamento.AgruparPorPessoa(new[] { C("a1", "Ana", "10.0.0.1"), C("b1", "Bia", "10.0.0.2", mao: 50),
            C("a2", "Ana", "10.0.0.1", mao: 10) }, pid);
        Assert.Equal(new[] { "Ana", "Bia" }, comMao.Select(x => x.Nome));
        Assert.Equal(Depois(10), comMao[0].MaoLevantadaEm);
        Assert.Equal(new[] { "a2" }, comMao[0].ConexoesComMao);

        var aposUma = Agrupamento.AgruparPorPessoa(new[] { C("b1", "Bia", "10.0.0.2"), C("a2", "Ana", "10.0.0.1", mao: 10) }, pid);
        Assert.True(aposUma.Count == 2 && aposUma[0].Nome == "Ana" && aposUma[0].Conexoes == 1 && aposUma[0].MaoLevantada);
        Assert.Equal(new[] { "Bia" }, Agrupamento.AgruparPorPessoa(new[] { C("b1", "Bia", "10.0.0.2") }, pid).Select(x => x.Nome));
        Assert.Equal(2, comMao.Count(x => x.MaoLevantada));

        var l2 = new AttendanceLedger(() => T0);
        l2.Connected("p1", "10.0.0.5", at: T0); l2.Identified("p1", "Carla", T0);
        l2.Connected("p2", "10.0.0.5", at: Depois(30)); l2.Identified("p2", "Carla Souza", Depois(30));
        var dois = Agrupamento.AgruparPorPessoa(new[] { C("p1", "Carla", "10.0.0.5"), C("p2", "Carla Souza", "10.0.0.5") },
            l2.PessoaId, p => l2.ResumoDaPessoa(p)?.Nome);
        Assert.True(dois.Count == 1 && dois[0].Conexoes == 2 && dois[0].Nome == "Carla Souza");
    }

    [Fact]
    public void ConexoesComDescricaoESaida()
    {
        var l = new AttendanceLedger(() => T0);
        l.SetAccruing(true, T0);
        l.Connected("a", "10.0.0.1", at: T0); l.Identified("a", "Ana", T0);
        l.Connected("b", "10.0.0.1", at: Depois(30)); l.Identified("b", "Ana B", Depois(30));
        var id = l.PessoaId("a")!;
        var r = l.ResumoDaPessoa(id, Depois(60))!;
        Assert.True(r.Conexoes.Count == 2 && r.Conexoes.All(c => c.Ativa));
        Assert.Null(r.Conexoes[0].Descricao);
        l.Environment("a", UaSafari);
        l.Environment("b", "lixo");
        r = l.ResumoDaPessoa(id, Depois(60))!;
        Assert.Equal("Safari no Mac", r.Conexoes[0].Descricao);
        Assert.Null(r.Conexoes[^1].Descricao);
        l.Disconnected("a", Depois(90));
        r = l.ResumoDaPessoa(id, Depois(100))!;
        var a = r.Conexoes[0];
        Assert.True(!a.Ativa && a.SaiuAs == Depois(90) && a.Descricao == "Safari no Mac" && r.Conexoes[^1].Ativa);
        Assert.True(a.EntrouAs == T0 && r.Conexoes[^1].EntrouAs == Depois(30));
        Assert.True(r.NaAula == 100 && r.AVista == 100 && r.Nomes.Count == 2 && r.Desconexoes == 0);
    }

    [Fact]
    public void TetoDeConexoes()
    {
        var l = new AttendanceLedger(() => T0);
        for (var i = 0; i < AttendanceLedger.MaxNomes + 3; i++)
        {
            l.Connected($"c{i}", "10.0.0.9", at: Depois(i)); l.Identified($"c{i}", "N", Depois(i));
            if (i == 5) l.Disconnected("c5", Depois(6));
        }
        var r = l.ResumoDaPessoa(l.PessoaId("c0")!, Depois(100))!;
        Assert.Equal(AttendanceLedger.MaxNomes, r.Conexoes.Count);
        Assert.DoesNotContain(r.Conexoes, c => c.Id == "c5");
    }

    [Fact]
    public void ReconexoesDoMesmoNavegadorReaproveitamALinha()
    {
        var l = new AttendanceLedger(() => T0);
        l.SetAccruing(true, T0);
        void Entrar(string id, string ua, double s) { l.Connected(id, "10.0.0.5", at: Depois(s)); l.Identified(id, "Ana", Depois(s)); l.Environment(id, ua); }
        Entrar("s1", UaSafari, 0); Entrar("c1", UaChrome, 5);
        for (var k = 0; k < 3; k++)
        {
            double b = 60 + k * 60;
            l.Disconnected(k == 0 ? "s1" : $"s{k + 1}", Depois(b));
            l.Disconnected(k == 0 ? "c1" : $"c{k + 1}", Depois(b));
            Entrar($"s{k + 2}", UaSafari, b + 2); Entrar($"c{k + 2}", UaChrome, b + 3);
        }
        var r = l.ResumoDaPessoa(l.PessoaId("s4")!, Depois(300))!;
        Assert.Equal(2, r.Conexoes.Count);
        Assert.All(r.Conexoes, c => Assert.True(c.Ativa));
        Assert.Equal(new[] { Depois(0), Depois(5) }, r.Conexoes.Select(c => c.EntrouAs).OrderBy(x => x));
        Assert.Equal(new HashSet<string> { "Safari no Mac", "Chrome no Mac" }, r.Conexoes.Select(c => c.Descricao!).ToHashSet());
        Assert.Equal(3, r.Desconexoes);

        var l2 = new AttendanceLedger(() => T0);
        l2.SetAccruing(true, T0);
        foreach (var (id, k) in new[] { ("x1", 0), ("x2", 1) }) { l2.Connected(id, "10.0.0.6", at: Depois(k)); l2.Identified(id, "Beto", Depois(k)); l2.Environment(id, UaSafari); }
        var r2 = l2.ResumoDaPessoa(l2.PessoaId("x1")!, Depois(10))!;
        Assert.True(r2.Conexoes.Count == 2 && r2.Conexoes.All(c => c.Ativa));
    }

    [Fact]
    public void VisibilidadePorConexao()
    {
        var l = new AttendanceLedger(() => T0);
        l.SetAccruing(true, T0);
        l.Connected("v1", "10.0.0.7", true, T0); l.Identified("v1", "Carla", T0);
        l.Connected("v2", "10.0.0.7", false, Depois(5)); l.Identified("v2", "Carla", Depois(5));
        var id = l.PessoaId("v1")!;
        ConexaoDaPessoa? Reg(string cid) => l.ResumoDaPessoa(id, Depois(100))!.Conexoes.FirstOrDefault(c => c.Id == cid);
        Assert.True(Reg("v1")!.Visivel && !Reg("v2")!.Visivel);
        l.Visibility("v1", false, Depois(20));
        Assert.True(!Reg("v1")!.Visivel && Reg("v1")!.Ativa);
        l.Visibility("v2", true, Depois(30));
        Assert.True(Reg("v2")!.Visivel && !Reg("v1")!.Visivel);
        Assert.Equal(100, l.ResumoDaPessoa(id, Depois(100))!.NaAula);
    }

    [Fact]
    public void IdentidadeENomes()
    {
        var l = new AttendanceLedger(() => T0);
        l.SetAccruing(true, T0);
        l.Connected("c1", "10.0.0.1", at: T0); l.Identified("c1", "Ana", T0);
        var id = l.PessoaId("c1");
        Assert.True(id != null && l.PessoaIdPorNome("  ANA ") == id);
        l.Identified("c1", "Ana Maria", Depois(60));
        var r = l.ResumoDaPessoa(id!, Depois(60))!;
        Assert.True(r.Nomes.Count == 2 && r.Nomes[1].ViaIP && !r.Nomes[0].ViaIP);
        Assert.True(r.Nomes[1].Atual && !r.Nomes[0].Atual && r.Nome == "Ana Maria");
        Assert.True(l.PessoaIdPorNome("ana") == id && l.PessoaIdPorNome("ANA MARÍA") == id);
        Assert.Null(l.PessoaIdPorNome("Desconhecida"));
        l.Disconnected("c1", Depois(120));
        var apos = l.ResumoDaPessoa(id!, Depois(130));
        Assert.True(apos != null && !apos.Conectada && apos.UltimaSaidaAs == Depois(120));
        Assert.Null(l.Resumo("c1"));
        Assert.Equal(id, l.PessoaIdPorNome("Ana"));

        l.Connected("c2", "10.0.0.2", at: Depois(200)); l.Identified("c2", "Bia", Depois(200));
        l.Connected("c3", "10.0.0.3", at: Depois(210)); l.Identified("c3", "Bia", Depois(210));
        Assert.True(l.PessoaId("c3") != l.PessoaId("c2") && l.PessoaIdPorNome("bia") == l.PessoaId("c2"));

        l.Connected("c4", "10.0.0.4", at: Depois(300));
        var idAntigo = l.PessoaId("c4")!;
        l.Identified("c4", "ana maria", Depois(310));
        Assert.Equal(id, l.ResumoDaPessoa(idAntigo, Depois(320))!.PessoaId);
        Assert.Equal(id, l.PessoaId("c4"));
        Assert.Equal(id, l.IdAtual(idAntigo));

        l.Connected("c5", "10.0.0.5", at: Depois(330));
        var todos = l.Todos(Depois(340));
        Assert.True(todos.Count == 3 && todos.All(x => x.Nome != null));
    }

    [Fact]
    public void TetoDeNomes()
    {
        var l = new AttendanceLedger(() => T0);
        l.Connected("c", "1.1.1.1", at: T0);
        for (var i = 1; i <= 25; i++) l.Identified("c", $"N{i}", Depois(i));
        var r = l.Resumo("c")!;
        Assert.True(r.Nomes.Count == AttendanceLedger.MaxNomes && r.Nomes[0].Nome == "N6" && r.Nomes[^1].Atual);
    }

    private static (List<AttendanceSummary> Resumos, DateTime Fim) CenarioDoCsv()
    {
        var l = new AttendanceLedger(() => T0);
        l.SetAccruing(true, T0);
        l.Connected("a1", "10.0.0.1", at: T0); l.Identified("a1", "Ana", T0);
        l.Connected("e1", "10.0.0.2", at: Depois(60)); l.Identified("e1", "Élio", Depois(60));
        l.Visibility("e1", false, Depois(120));
        l.Connected("x1", "10.0.0.3", at: T0); l.Identified("x1", "=cmd;x", T0); l.Disconnected("x1", T0);
        l.Disconnected("a1", Depois(600));
        l.Connected("a2", "10.0.0.9", at: Depois(700)); l.Identified("a2", "ANA", Depois(700)); l.Disconnected("a2", Depois(760));
        l.Connected("n1", "10.0.0.4", at: Depois(10));
        var fim = Depois(800);
        return (l.Todos(fim), fim);
    }

    [Fact]
    public void CsvComBytesExatos()
    {
        var (resumos, fim) = CenarioDoCsv();
        var csv = ChamadaCSV.Gerar(resumos, fim, TimeZoneInfo.Utc);
        var esperado = "﻿Nome;Presença;Entrou;Saiu;Minutos na transmissão;Minutos vendo;Percentual vendo\r\n"
            + "\"'=cmd;x\";Presente;14/11/2023 22:13;14/11/2023 22:13;0,0;0,0;0,0\r\n"
            + "ANA;Presente;14/11/2023 22:13;14/11/2023 22:26;11,0;11,0;100,0\r\n"
            + "Élio;Presente;14/11/2023 22:14;14/11/2023 22:26;12,3;1,0;8,1\r\n";
        Assert.Equal(esperado, Encoding.UTF8.GetString(csv[3..]).Insert(0, "﻿"));
        Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, csv[..3]);
        Assert.Equal(Encoding.UTF8.GetBytes(esperado), csv);
    }

    [Fact]
    public void CsvCampos()
    {
        Assert.Equal("\"a\"\"b\"", ChamadaCSV.Campo("a\"b"));
        Assert.Equal("\"l1\nl2\"", ChamadaCSV.Campo("l1\nl2"));
        Assert.Equal("'@x", ChamadaCSV.Campo("@x"));
        Assert.Equal("'+1", ChamadaCSV.Campo("+1"));
        Assert.Equal("'-1", ChamadaCSV.Campo("-1"));
        Assert.Equal("'\tx", ChamadaCSV.Campo("\tx"));
        Assert.Equal("Ana", ChamadaCSV.Campo("Ana"));
    }

    [Fact]
    public void EscritorNaoSobrescreve()
    {
        var (resumos, fim) = CenarioDoCsv();
        var baseDir = Path.Combine(Path.GetTempPath(), $"chamada-teste-{Guid.NewGuid()}");
        try
        {
            var pasta = Path.Combine(baseDir, "Listas de presença");
            Assert.IsType<ResultadoDaChamada.Vazia>(ChamadaWriter.Salvar(Array.Empty<AttendanceSummary>(), fim, pasta, TimeZoneInfo.Utc));
            Assert.False(Directory.Exists(pasta));
            string Nome(ResultadoDaChamada r) => Path.GetFileName(((ResultadoDaChamada.Salva)r).Arquivo);
            var r1 = ChamadaWriter.Salvar(resumos, fim, pasta, TimeZoneInfo.Utc);
            var r2 = ChamadaWriter.Salvar(resumos, fim, pasta, TimeZoneInfo.Utc);
            var r3 = ChamadaWriter.Salvar(resumos, fim, pasta, TimeZoneInfo.Utc);
            Assert.Equal("lista-de-presenca-2023-11-14-2226.csv", Nome(r1));
            Assert.Equal("lista-de-presenca-2023-11-14-2226-2.csv", Nome(r2));
            Assert.Equal("lista-de-presenca-2023-11-14-2226-3.csv", Nome(r3));
            var s1 = (ResultadoDaChamada.Salva)r1;
            Assert.Equal(3, s1.Alunos);
            Assert.Equal(ChamadaCSV.Gerar(resumos, fim, TimeZoneInfo.Utc), File.ReadAllBytes(s1.Arquivo));
            var comum = Path.Combine(baseDir, "arquivo.txt");
            File.WriteAllText(comum, "x");
            Assert.IsType<ResultadoDaChamada.Falhou>(ChamadaWriter.Salvar(resumos, fim, Path.Combine(comum, "sub"), TimeZoneInfo.Utc));
        }
        finally { try { Directory.Delete(baseDir, true); } catch { } }
    }

    [Fact]
    public void FormatarDuracao()
    {
        Assert.Equal("42 s", Duracao.Formatar(42));
        Assert.Equal("42 min 10 s", Duracao.Formatar(42 * 60 + 10));
        Assert.Equal("1 h 02 min", Duracao.Formatar(3720));
    }
}
