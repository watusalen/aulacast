using AulaCast.Core.Jogo;
using static AulaCast.Core.Jogo.JogoManagerService;

namespace AulaCast.Core.Tests;

// JogoTests.swift, parte do JogoManagerService (fila, mesas, rodada, saída e volta, castigo, ranking).
public class JogoManagerTests
{
    private readonly List<(double Espera, Action Acao)> agenda = new();

    private JogoManagerService Novo(bool comOrdem = false)
    {
        var j = new JogoManagerService();
        agenda.Clear();
        j.Agendar = (t, a) => agenda.Add((t, a));
        j.CriarBaralho = comOrdem ? Ordem : () => Baralho.ComOrdem(Array.Empty<Carta>());
        j.DefinirHabilitado(true);
        j.DefinirLugares(2);
        return j;
    }

    private static Baralho Ordem() => Baralho.ComOrdem(new[] { "10S", "10H", "10D", "9S", "8H", "7D" }.Select(c => Carta.De(c)!.Value)
        .Concat(Enumerable.Repeat(new Carta("2", Naipe.Copas), 40)));

    private void Rodar(int n = 1)
    {
        for (var k = 0; k < n && agenda.Count > 0; k++)
        {
            var a = agenda[0];
            agenda.RemoveAt(0);
            a.Acao();
        }
    }

    private static Dictionary<string, object?> MesaDe(JogoManagerService j, string p) => (Dictionary<string, object?>)j.Visao(p)["mesa"]!;

    [Fact]
    public void FilaAbreMesa()
    {
        var j = Novo();
        Assert.Equal(Entrada.NaFila, j.Entrar("a", "Ana"));
        Assert.Equal(Entrada.NaMesa, j.Entrar("b", "Bia"));
        Assert.True(j.Mesas.Count == 1 && j.Resumo.NaFila == 0);
        var off = new JogoManagerService();
        off.DefinirHabilitado(false);
        Assert.Equal(Entrada.Desligado, off.Entrar("x", "X"));
    }

    [Fact]
    public void RodadaCompleta()
    {
        var k = Novo(comOrdem: true);
        k.Entrar("a", "Ana"); k.Entrar("b", "Bia");
        k.Apostar("a", 50); k.Apostar("b", 20);
        var m = k.Mesas[1];
        Assert.True(m.Fase == Fase.Jogando && m.Vez == 0);
        Assert.True(m.Assentos[0].Cartas.Count == 2 && m.Banca.Count == 2);
        var banca = (Dictionary<string, object?>)MesaDe(k, "a")["banca"]!;
        Assert.Equal("??", ((List<string>)banca["cartas"]!)[1]);
        k.Jogar("b", Jogada.Parar);
        Assert.Equal(0, k.Mesas[1].Vez);
        k.Jogar("a", Jogada.Parar);
        k.Jogar("b", Jogada.Parar);
        Rodar(4);
        m = k.Mesas[1];
        Assert.True(m.Fase == Fase.Fim && m.Revelada);
        Assert.Equal(2, k.Ranking().Count);
        Assert.Equal(m.Assentos.Sum(a => a.Delta), k.Ranking().Sum(r => r.Ganhos));
    }

    [Fact]
    public void SaidaEVolta()
    {
        var s = Novo(comOrdem: true);
        s.Entrar("a", "Ana"); s.Entrar("b", "Bia");
        s.Apostar("a", 50); s.Apostar("b", 20);
        s.Sair("a");
        Assert.Equal(1, s.Mesas[1].Vez);
        Assert.False(s.EstaNoJogo("a"));
        var antes = (int)s.Visao("a")["saldo"]!;
        Assert.Equal(SaldoInicial - 50, antes);
        Assert.Equal(Entrada.Voltou, s.Entrar("a", "Ana"));
        Assert.Equal((int)Math.Round(antes * 0.75, MidpointRounding.AwayFromZero), (int)s.Visao("a")["saldo"]!);
        s.Sair("b"); s.Sair("a");
        Assert.Empty(s.Mesas);
        Assert.Equal(Entrada.NaFila, s.Entrar("a", "Ana"));
    }

    [Fact]
    public void FimDeAulaAvisaTodos()
    {
        var e = Novo();
        e.Entrar("a", "Ana"); e.Entrar("b", "Bia");
        var avisados = new HashSet<string>();
        e.AoMudar = s => avisados.UnionWith(s);
        e.EncerrarTudo();
        Assert.True(e.Mesas.Count == 0 && avisados.SetEquals(new[] { "a", "b" }));
    }

    [Fact]
    public void PadroesELimites()
    {
        var r = Novo();
        Assert.True(new JogoManagerService().Habilitado);
        Assert.IsType<Dictionary<string, object?>>(r.Visao("a")["ranking"]);
        r.DefinirLugares(9);
        Assert.Equal(6, r.Lugares);
        r.DefinirLugares(1);
        Assert.Equal(2, r.Lugares);
    }

    [Fact]
    public void FecharDepoisDeSair()
    {
        var f = Novo(comOrdem: true);
        f.Entrar("a", "Ana"); f.Entrar("b", "Bia");
        f.Sair("a");
        Assert.Equal(true, f.Visao("a")["podeVoltar"]);
        f.Sair("a");
        Assert.False(f.Visao("a").ContainsKey("podeVoltar"));
        Assert.Equal("fora", f.Visao("a")["estado"]);
        Assert.Equal(Entrada.NaFila, f.Entrar("a", "Ana"));
    }

    [Fact]
    public void FilaSentaNoLugarVago()
    {
        var q = Novo(comOrdem: true);
        q.Entrar("a", "Ana"); q.Entrar("b", "Bia"); q.Entrar("c", "Cris");
        Assert.Equal("fila", q.Visao("c")["estado"]);
        q.Sair("b");
        q.Apostar("a", 10);
        q.Jogar("a", Jogada.Parar);
        Rodar(8);
        Assert.Equal("mesa", q.Visao("c")["estado"]);
        Assert.True(q.Mesas[1].Assentos.Any(a => a.PessoaId == "c") && !q.Mesas[1].Assentos.Any(a => a.PessoaId == "b"));
        Assert.False(q.Visao("b").ContainsKey("podeVoltar"));
    }

    [Fact]
    public void CastigoNaoTravaAMesa()
    {
        var w = Novo(comOrdem: true);
        w.Entrar("a", "Ana"); w.Entrar("b", "Bia");
        w.Sair("a");
        w.Entrar("a", "Ana");
        w.Sair("b");
        Rodar(1);
        Assert.Equal(true, MesaDe(w, "a")["podeApostar"]);
    }

    [Fact]
    public void MaoDeQuemSaiuEnfrentaABanca()
    {
        var h = Novo(comOrdem: true);
        h.Entrar("a", "Ana"); h.Entrar("b", "Bia");
        h.Apostar("a", 50); h.Apostar("b", 20);
        h.Sair("a");
        h.Jogar("b", Jogada.Parar);
        Rodar(4);
        Assert.Equal(Desfecho.Vitoria, h.Mesas[1].Assentos[0].Desfecho);
    }

    [Fact]
    public void ApostaVoltaAoEncerrar()
    {
        var t = Novo(comOrdem: true);
        t.Entrar("a", "Ana"); t.Entrar("b", "Bia");
        t.Apostar("a", 50); t.Apostar("b", 20);
        t.EncerrarTudo();
        Assert.Equal(SaldoInicial, t.Visao("a")["saldo"]);
    }

    [Fact]
    public void TempoEsgotado()
    {
        var z = Novo(comOrdem: true);
        z.Entrar("a", "Ana"); z.Entrar("b", "Bia");
        z.Apostar("a", 10); z.Apostar("b", 10);
        agenda.RemoveAll(x => x.Espera == PrazoDaAposta);
        Rodar(1);
        Assert.True(z.Mesas[1].Assentos[0].TempoEsgotado && z.Mesas[1].Assentos[0].Estado == EstadoDoAssento.Parou);
    }

    [Fact]
    public void RankingEmpateDivideAPosicao()
    {
        var g = Novo(comOrdem: true);
        g.Entrar("a", "Ana"); g.Entrar("b", "Bia");
        g.Apostar("a", 10); g.Apostar("b", 10);
        g.EncerrarTudo();
        var rk = g.Ranking();
        Assert.True(rk.Count == 2 && rk.All(x => x.Posicao == 1));
    }

    [Fact]
    public void ApostaRepetidaNoPrazo()
    {
        var j = Novo(comOrdem: true);
        j.Entrar("a", "Ana"); j.Entrar("b", "Bia");
        j.Apostar("a", 20); j.Apostar("b", 10);
        j.Jogar("a", Jogada.Parar); j.Jogar("b", Jogada.Parar);
        Rodar(4); // banca e resolução
        // próxima rodada: ninguém aposta, o prazo repete a última aposta
        while (agenda.Count > 0 && j.Mesas[1].Fase != Fase.Apostando) Rodar(1);
        Assert.Equal(Fase.Apostando, j.Mesas[1].Fase);
        Rodar(1);
        Assert.True(j.Mesas[1].Assentos[0].ApostaRepetida && j.Mesas[1].Assentos[0].Aposta == 20);
    }

    [Fact]
    public void ApostaSoMultiploDeDezDentroDoSaldo()
    {
        var j = Novo(comOrdem: true);
        j.Entrar("a", "Ana"); j.Entrar("b", "Bia");
        j.Apostar("a", 15);
        j.Apostar("a", 5);
        j.Apostar("a", SaldoInicial + 10);
        Assert.Equal(0, j.Mesas[1].Assentos[0].Aposta);
        j.Apostar("a", 30); // múltiplo de 10 que não é ficha também vale (docs/04, 3.19)
        Assert.Equal(30, j.Mesas[1].Assentos[0].Aposta);
    }
}
