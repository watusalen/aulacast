namespace AulaCast.Core.Jogo;

public sealed record LinhaDoRanking(int Posicao, string PessoaId, string Nome, int Ganhos)
{
    public string Id => PessoaId;
}

public sealed record ResumoDoJogo(int Mesas = 0, int Jogando = 0, int NaFila = 0, IReadOnlyList<LinhaDoRanking>? Ranking = null)
{
    public IReadOnlyList<LinhaDoRanking> Ranking { get; init; } = Ranking ?? Array.Empty<LinhaDoRanking>();
}

/// Fila, mesas e ranking do 21 (ADR-013), sem rede (`JogoManagerService`). Os prazos vêm de `Agendar`.
/// No Swift `Mesa` e `Assento` são valores copiados e regravados; aqui são objetos mexidos no lugar, com o mesmo efeito.
public sealed class JogoManagerService : Observavel
{
    public const int SaldoInicial = 500, ApostaMinima = 10, LugaresMin = 2, LugaresMax = 6, LugaresPadrao = 4, RepeticoesDaAposta = 2;
    public static readonly int[] Fichas = { 10, 20, 50, 100 };
    public const double PrazoDaAposta = 20, PrazoDaJogada = 15, RitmoDaBanca = 1, PausaEntreRodadas = 6, PenalidadeDaVolta = 0.25;

    private bool habilitado = true;
    public bool Habilitado { get => habilitado; private set => Definir(ref habilitado, value); }
    private int lugares = LugaresPadrao;
    public int Lugares { get => lugares; private set => Definir(ref lugares, value); }
    private ResumoDoJogo resumo = new();
    public ResumoDoJogo Resumo { get => resumo; private set { resumo = value; Avisar(); } }

    public Action<ISet<string>> AoMudar { get; set; } = _ => { };
    public Action<double, Action> Agendar { get; set; } = (s, a) => Despachante.Depois(s, a);
    public Func<DateTime> Agora { get; set; } = () => DateTime.Now;
    public Func<Baralho> CriarBaralho { get; set; } = () => new Baralho();

    private sealed class Carteira
    {
        public string Nome = "";
        public int Saldo = SaldoInicial, Ganhos;
        public bool Jogou;
    }

    public enum EstadoDoAssento { Espera, Parou, Estourou, Blackjack, Saiu, Fora }
    public sealed class Assento
    {
        public string PessoaId { get; }
        public string Nome { get; set; }
        public int Aposta, Base, Castigo, Delta, Repeticoes;
        public List<Carta> Cartas = new();
        public bool Participa, Dobrou, Ausente, TempoEsgotado, ApostaRepetida;
        public EstadoDoAssento Estado = EstadoDoAssento.Espera;
        public Desfecho? Desfecho;
        public Assento(string pessoaId, string nome) { PessoaId = pessoaId; Nome = nome; }
    }

    public enum Fase { Apostando, Jogando, Banca, Fim }
    public sealed class Mesa
    {
        public int Id { get; init; }
        public List<Assento> Assentos = new();
        public Fase Fase = Fase.Apostando;
        public List<Carta> Banca = new();
        public bool Revelada;
        public int? Vez;
        public int Rodada = 1;
        public string Mensagem = "Façam suas apostas";
        public DateTime? Prazo;
        internal Baralho Baralho = null!;
        internal int Geracao;
    }

    public enum Entrada { Desligado, NaFila, NaMesa, Voltou }
    public enum Jogada { Pedir, Parar, Dobrar }

    private readonly Dictionary<string, Carteira> carteiras = new();
    private readonly List<(string PessoaId, string Nome)> fila = new();
    private readonly Dictionary<int, Mesa> mesas = new();
    public IReadOnlyDictionary<int, Mesa> Mesas => mesas;
    private readonly Dictionary<string, int> mesaDe = new();
    private int proximaMesa = 1;

    public int? Saldo(string pessoaId) => carteiras.TryGetValue(pessoaId, out var c) ? c.Saldo : null;
    public int TamanhoDaFila => fila.Count;
    public IReadOnlyList<(string PessoaId, string Nome)> Fila => fila;

    public void DefinirHabilitado(bool ligado)
    {
        if (ligado == Habilitado) return;
        Habilitado = ligado;
        if (!ligado) EncerrarTudo(); else AtualizarResumo();
    }

    public void DefinirLugares(int n)
    {
        var v = Math.Clamp(n, LugaresMin, LugaresMax);
        if (v == Lugares) return;
        Lugares = v;
        FormarMesas();
        AvisarFila();
        AtualizarResumo();
    }

    public Entrada Entrar(string pessoaId, string nome)
    {
        if (!Habilitado) return Entrada.Desligado;
        if (!carteiras.TryGetValue(pessoaId, out var cart)) carteiras[pessoaId] = cart = new Carteira { Nome = nome };
        else cart.Nome = nome;
        if (mesaDe.TryGetValue(pessoaId, out var id) && mesas.TryGetValue(id, out var m) && m.Assentos.FindIndex(a => a.PessoaId == pessoaId) is var i and >= 0)
        {
            if (!m.Assentos[i].Ausente) return Entrada.NaMesa;
            var antes = cart.Saldo;
            var depois = (int)Math.Round(antes * (1 - PenalidadeDaVolta), MidpointRounding.AwayFromZero);
            cart.Saldo = depois;
            cart.Ganhos += depois - antes;
            m.Assentos[i].Ausente = false;
            m.Assentos[i].Nome = nome;
            m.Assentos[i].Castigo = 1;
            m.Mensagem = $"{nome} voltou (−{(int)(PenalidadeDaVolta * 100)}%)";
            AvisarMesa(m);
            AtualizarResumo();
            return Entrada.Voltou;
        }
        if (fila.Any(f => f.PessoaId == pessoaId)) return Entrada.NaFila;
        fila.Add((pessoaId, nome));
        FormarMesas();
        AvisarFila();
        AtualizarResumo();
        return mesaDe.ContainsKey(pessoaId) ? Entrada.NaMesa : Entrada.NaFila;
    }

    public void Sair(string pessoaId)
    {
        var f = fila.FindIndex(x => x.PessoaId == pessoaId);
        if (f >= 0)
        {
            fila.RemoveAt(f);
            AoMudar(new HashSet<string> { pessoaId });
            AvisarFila();
            AtualizarResumo();
            return;
        }
        if (!mesaDe.TryGetValue(pessoaId, out var id) || !mesas.TryGetValue(id, out var m)) return;
        var i = m.Assentos.FindIndex(a => a.PessoaId == pessoaId);
        if (i < 0) return;
        if (m.Assentos[i].Ausente)
        {
            mesaDe.Remove(pessoaId);
            AoMudar(new HashSet<string> { pessoaId });
            return;
        }
        m.Assentos[i].Ausente = true;
        if (m.Fase == Fase.Apostando) m.Assentos[i].Aposta = 0;
        var vezDela = false;
        if (m.Fase == Fase.Jogando && m.Assentos[i].Participa && m.Assentos[i].Estado == EstadoDoAssento.Espera)
        {
            m.Assentos[i].Estado = EstadoDoAssento.Parou;
            vezDela = m.Vez == i;
        }
        m.Mensagem = $"{m.Assentos[i].Nome} saiu. A mesa continua";
        if (m.Assentos.All(a => a.Ausente))
        {
            FecharMesa(id, new HashSet<string> { pessoaId });
            AtualizarResumo();
            return;
        }
        AoMudar(new HashSet<string> { pessoaId });
        if (m.Fase == Fase.Apostando && ApostasCompletas(m)) ComecarRodada(id);
        else if (vezDela) ProximaVez(id, i);
        else AvisarMesa(m);
        AtualizarResumo();
    }

    public bool EstaNoJogo(string pessoaId) =>
        fila.Any(f => f.PessoaId == pessoaId)
        || (mesaDe.TryGetValue(pessoaId, out var id) && mesas.TryGetValue(id, out var m)
            && m.Assentos.FirstOrDefault(a => a.PessoaId == pessoaId) is { Ausente: false });

    public void EncerrarTudo()
    {
        var afetados = TodosOsEnvolvidos();
        foreach (var m in mesas.Values.Where(m => m.Fase is Fase.Jogando or Fase.Banca))
            foreach (var a in m.Assentos.Where(a => a.Participa))
                if (carteiras.TryGetValue(a.PessoaId, out var c)) c.Saldo += a.Aposta;
        mesas.Clear();
        mesaDe.Clear();
        fila.Clear();
        AoMudar(afetados);
        AtualizarResumo();
    }

    public void Apostar(string pessoaId, int valor)
    {
        if (Achar(pessoaId) is not var (id, i)) return;
        var m = mesas[id];
        if (m.Fase != Fase.Apostando || !PodeApostar(m.Assentos[i]) || valor < ApostaMinima || valor % ApostaMinima != 0
            || valor > (carteiras.TryGetValue(pessoaId, out var c) ? c.Saldo : 0)) return;
        var a = m.Assentos[i];
        a.Aposta = valor; a.Repeticoes = 0; a.ApostaRepetida = false;
        if (ApostasCompletas(m)) ComecarRodada(id); else AvisarMesa(m);
    }

    public void Jogar(string pessoaId, Jogada jogada)
    {
        if (Achar(pessoaId) is not var (id, i)) return;
        var m = mesas[id];
        var a = m.Assentos[i];
        if (m.Fase != Fase.Jogando || m.Vez != i || a.Estado != EstadoDoAssento.Espera) return;
        switch (jogada)
        {
            case Jogada.Parar:
                a.Estado = EstadoDoAssento.Parou;
                ProximaVez(id, i);
                break;
            case Jogada.Pedir:
                a.Cartas.Add(m.Baralho.Comprar());
                var v = Regras.ValorDaMao(a.Cartas);
                if (v.Estourou) a.Estado = EstadoDoAssento.Estourou; else if (v.Total == 21) a.Estado = EstadoDoAssento.Parou;
                if (a.Estado == EstadoDoAssento.Espera) NovoPrazoDaJogada(id); else ProximaVez(id, i);
                break;
            case Jogada.Dobrar:
                if (!PodeDobrar(a, pessoaId)) return;
                carteiras[pessoaId].Saldo -= a.Aposta;
                a.Aposta *= 2;
                a.Dobrou = true;
                a.Cartas.Add(m.Baralho.Comprar());
                a.Estado = Regras.ValorDaMao(a.Cartas).Estourou ? EstadoDoAssento.Estourou : EstadoDoAssento.Parou;
                ProximaVez(id, i);
                break;
        }
    }

    internal bool PodeDobrar(Assento a, string pessoaId) =>
        a.Cartas.Count == 2 && !a.Dobrou && a.Estado == EstadoDoAssento.Espera && (carteiras.TryGetValue(pessoaId, out var c) ? c.Saldo : 0) >= a.Aposta;

    private void FormarMesas()
    {
        while (fila.Count >= Lugares)
        {
            var grupo = fila.Take(Lugares).ToList();
            fila.RemoveRange(0, Lugares);
            var id = proximaMesa++;
            var m = new Mesa { Id = id, Assentos = grupo.Select(g => new Assento(g.PessoaId, g.Nome)).ToList(), Baralho = CriarBaralho() };
            foreach (var a in m.Assentos) mesaDe[a.PessoaId] = id;
            m.Prazo = Agora().AddSeconds(PrazoDaAposta);
            mesas[id] = m;
            AvisarMesa(m);
            AgendarPrazoDaAposta(id);
        }
    }

    private void FecharMesa(int id, ISet<string>? tambemAvisar = null)
    {
        if (!mesas.Remove(id, out var m)) return;
        var afetados = m.Assentos.Select(a => a.PessoaId).ToHashSet();
        if (tambemAvisar != null) afetados.UnionWith(tambemAvisar);
        foreach (var a in m.Assentos) if (mesaDe.TryGetValue(a.PessoaId, out var x) && x == id) mesaDe.Remove(a.PessoaId);
        AoMudar(afetados);
    }

    private (int, int)? Achar(string pessoaId)
    {
        if (!mesaDe.TryGetValue(pessoaId, out var id) || !mesas.TryGetValue(id, out var m)) return null;
        var i = m.Assentos.FindIndex(a => a.PessoaId == pessoaId);
        if (i < 0 || m.Assentos[i].Ausente) return null;
        return (id, i);
    }

    private static bool PodeApostar(Assento a) => !a.Ausente && a.Castigo == 0;
    private static bool ApostasCompletas(Mesa m)
    {
        var aptos = m.Assentos.Where(PodeApostar).ToList();
        return aptos.Count > 0 && aptos.All(a => a.Aposta > 0);
    }

    private void AgendarPrazoDaAposta(int id)
    {
        if (!mesas.TryGetValue(id, out var mesa)) return;
        var g = mesa.Geracao;
        Agendar(PrazoDaAposta, () =>
        {
            if (!mesas.TryGetValue(id, out var m) || m.Geracao != g || m.Fase != Fase.Apostando) return;
            foreach (var a in m.Assentos.Where(a => PodeApostar(a) && a.Aposta == 0))
            {
                var saldo = carteiras.TryGetValue(a.PessoaId, out var c) ? c.Saldo : 0;
                if (a.Base > 0 && saldo >= a.Base && a.Repeticoes < RepeticoesDaAposta)
                {
                    a.Aposta = a.Base; a.ApostaRepetida = true; a.Repeticoes++;
                }
            }
            if (m.Assentos.Any(a => a.Aposta > 0 && PodeApostar(a))) ComecarRodada(id);
            else
            {
                if (!m.Assentos.Any(PodeApostar))
                    foreach (var a in m.Assentos.Where(a => !a.Ausente && a.Castigo > 0)) a.Castigo--;
                m.Geracao++;
                m.Prazo = Agora().AddSeconds(PrazoDaAposta);
                AvisarMesa(m);
                AgendarPrazoDaAposta(id);
            }
        });
    }

    private void ComecarRodada(int id)
    {
        if (!mesas.TryGetValue(id, out var m)) return;
        m.Geracao++;
        m.Banca = new();
        m.Revelada = false;
        foreach (var a in m.Assentos)
        {
            a.Cartas = new(); a.Dobrou = false; a.Delta = 0; a.Desfecho = null; a.TempoEsgotado = false;
            var c = carteiras.GetValueOrDefault(a.PessoaId);
            var saldo = c?.Saldo ?? 0;
            if (PodeApostar(a) && a.Aposta > 0 && a.Aposta <= saldo)
            {
                c!.Saldo -= a.Aposta;
                c.Jogou = true;
                a.Base = a.Aposta;
                a.Participa = true;
                a.Estado = EstadoDoAssento.Espera;
            }
            else
            {
                if (!a.Ausente && a.Castigo > 0) a.Castigo--;
                a.Participa = false; a.Aposta = 0; a.ApostaRepetida = false; a.Estado = EstadoDoAssento.Fora;
            }
        }
        for (var k = 0; k < 2; k++)
        {
            foreach (var a in m.Assentos.Where(a => a.Participa)) a.Cartas.Add(m.Baralho.Comprar());
            m.Banca.Add(m.Baralho.Comprar());
        }
        foreach (var a in m.Assentos.Where(a => a.Participa && Regras.ValorDaMao(a.Cartas).Blackjack)) a.Estado = EstadoDoAssento.Blackjack;
        m.Fase = Fase.Jogando;
        m.Prazo = null;
        if (Regras.ValorDaMao(m.Banca).Blackjack)
        {
            m.Mensagem = "A banca tem blackjack";
            m.Revelada = true;
            m.Vez = null;
            AvisarMesa(m);
            var g = m.Geracao;
            Agendar(RitmoDaBanca, () => { if (mesas.TryGetValue(id, out var atual) && atual.Geracao == g) Resolver(id); });
            return;
        }
        ProximaVez(id, -1);
    }

    private void ProximaVez(int id, int depoisDe)
    {
        if (!mesas.TryGetValue(id, out var m)) return;
        m.Geracao++;
        var n = m.Assentos.FindIndex(depoisDe + 1, a => a.Participa && a.Estado == EstadoDoAssento.Espera);
        if (n < 0)
        {
            m.Vez = null;
            IniciarBanca(id);
            return;
        }
        m.Vez = n;
        m.Mensagem = $"Vez de {m.Assentos[n].Nome}";
        m.Prazo = Agora().AddSeconds(PrazoDaJogada);
        AvisarMesa(m);
        AgendarPrazoDaJogada(id, m.Geracao);
    }

    private void NovoPrazoDaJogada(int id)
    {
        if (!mesas.TryGetValue(id, out var m)) return;
        m.Geracao++;
        m.Prazo = Agora().AddSeconds(PrazoDaJogada);
        AvisarMesa(m);
        AgendarPrazoDaJogada(id, m.Geracao);
    }

    private void AgendarPrazoDaJogada(int id, int g) => Agendar(PrazoDaJogada, () =>
    {
        if (!mesas.TryGetValue(id, out var m) || m.Geracao != g || m.Fase != Fase.Jogando || m.Vez is not { } v) return;
        m.Assentos[v].TempoEsgotado = true;
        Jogar(m.Assentos[v].PessoaId, Jogada.Parar);
    });

    private void IniciarBanca(int id)
    {
        if (!mesas.TryGetValue(id, out var m)) return;
        m.Geracao++;
        m.Fase = Fase.Banca;
        m.Revelada = true;
        m.Vez = null;
        m.Prazo = null;
        m.Mensagem = "A banca revela a carta";
        AvisarMesa(m);
        var alguemParou = m.Assentos.Any(a => a.Estado == EstadoDoAssento.Parou);
        ComprarDaBanca(id, m.Geracao, alguemParou);
    }

    private void ComprarDaBanca(int id, int g, bool alguemParou) => Agendar(RitmoDaBanca, () =>
    {
        if (!mesas.TryGetValue(id, out var m) || m.Geracao != g) return;
        if (alguemParou && Regras.ValorDaMao(m.Banca).Total < 17)
        {
            m.Banca.Add(m.Baralho.Comprar());
            AvisarMesa(m);
            ComprarDaBanca(id, g, alguemParou);
        }
        else Resolver(id);
    });

    private void Resolver(int id)
    {
        if (!mesas.TryGetValue(id, out var m)) return;
        m.Geracao++;
        m.Revelada = true;
        m.Fase = Fase.Fim;
        m.Vez = null;
        foreach (var a in m.Assentos.Where(a => a.Participa))
        {
            var (retorno, desfecho) = a.Estado == EstadoDoAssento.Saiu ? (0, Desfecho.Derrota) : Regras.Pagamento(a.Aposta, a.Cartas, m.Banca);
            if (carteiras.TryGetValue(a.PessoaId, out var c)) { c.Saldo += retorno; c.Ganhos += retorno - a.Aposta; }
            a.Delta = retorno - a.Aposta;
            a.Desfecho = desfecho;
        }
        m.Mensagem = $"Fim da rodada {m.Rodada}";
        m.Prazo = Agora().AddSeconds(PausaEntreRodadas);
        AvisarMesa(m);
        AtualizarResumo();
        var g = m.Geracao;
        Agendar(PausaEntreRodadas, () => { if (mesas.TryGetValue(id, out var atual) && atual.Geracao == g) ProximaRodada(id); });
    }

    private void ProximaRodada(int id)
    {
        if (!mesas.TryGetValue(id, out var m)) return;
        m.Geracao++;
        m.Rodada++;
        m.Banca = new();
        m.Revelada = false;
        m.Vez = null;
        foreach (var a in m.Assentos)
        {
            if (carteiras.TryGetValue(a.PessoaId, out var c) && c.Saldo < ApostaMinima) c.Saldo = SaldoInicial;
            a.Cartas = new(); a.Participa = false; a.Estado = EstadoDoAssento.Espera; a.Delta = 0; a.Desfecho = null;
            a.Aposta = 0; a.TempoEsgotado = false; a.ApostaRepetida = false;
        }
        var saiuDaFila = false;
        var largaram = new HashSet<string>();
        while (fila.Count > 0 && m.Assentos.FindIndex(a => a.Ausente) is var livre and >= 0)
        {
            var novo = fila[0];
            var mesmo = m.Assentos.FindIndex(a => a.Ausente && a.PessoaId == novo.PessoaId);
            var i = mesmo >= 0 ? mesmo : livre;
            var antigo = m.Assentos[i].PessoaId;
            if (antigo != novo.PessoaId && mesaDe.TryGetValue(antigo, out var x) && x == id) { mesaDe.Remove(antigo); largaram.Add(antigo); }
            fila.RemoveAt(0);
            m.Assentos[i] = new Assento(novo.PessoaId, novo.Nome);
            mesaDe[novo.PessoaId] = id;
            saiuDaFila = true;
        }
        m.Fase = Fase.Apostando;
        m.Mensagem = "Façam suas apostas";
        m.Prazo = Agora().AddSeconds(PrazoDaAposta);
        AvisarMesa(m);
        if (saiuDaFila) { AvisarFila(); AoMudar(largaram); AtualizarResumo(); }
        AgendarPrazoDaAposta(id);
    }

    private HashSet<string> TodosOsEnvolvidos()
    {
        var s = fila.Select(f => f.PessoaId).ToHashSet();
        s.UnionWith(mesaDe.Keys);
        return s;
    }

    private void AvisarMesa(Mesa m)
    {
        AoMudar(m.Assentos.Select(a => a.PessoaId).ToHashSet());
        AtualizarResumo();
    }

    private void AvisarFila() => AoMudar(fila.Select(f => f.PessoaId).ToHashSet());

    private void AtualizarResumo()
    {
        var jogando = mesas.Values.Sum(m => m.Assentos.Count(a => !a.Ausente));
        Resumo = new ResumoDoJogo(mesas.Count, jogando, fila.Count, Ranking());
    }

    /// Quem mais ganhou, do maior para o menor; empate na pontuação, mesma posição (1, 1, 3).
    /// Desempate pelo nome em NFC, como a comparação de `String` do Swift (equivalência canônica).
    public List<LinhaDoRanking> Ranking()
    {
        var ordenado = carteiras.Where(kv => kv.Value.Jogou)
            .OrderByDescending(kv => kv.Value.Ganhos).ThenBy(kv => kv.Value.Nome.Normalize(System.Text.NormalizationForm.FormC), StringComparer.Ordinal).ToList();
        return ordenado.Select(e => new LinhaDoRanking(ordenado.Count(o => o.Value.Ganhos > e.Value.Ganhos) + 1, e.Key, e.Value.Nome, e.Value.Ganhos)).ToList();
    }

    public void ZerarRanking()
    {
        foreach (var c in carteiras.Values) { c.Ganhos = 0; c.Jogou = false; }
        AtualizarResumo();
        AoMudar(TodosOsEnvolvidos());
    }

    public void NovaAula()
    {
        EncerrarTudo();
        carteiras.Clear();
        AtualizarResumo();
    }

    /// `GAME_STATE` de uma pessoa. Nunca traz a carta fechada da banca.
    public Dictionary<string, object?> Visao(string pessoaId)
    {
        var o = new Dictionary<string, object?> { ["habilitado"] = Habilitado, ["lugares"] = Lugares, ["fichas"] = Fichas };
        if (mesaDe.TryGetValue(pessoaId, out var id) && mesas.TryGetValue(id, out var m) && m.Assentos.FirstOrDefault(a => a.PessoaId == pessoaId) is { } eu)
        {
            var ativa = !eu.Ausente;
            o["estado"] = ativa ? "mesa" : "fora";
            o["mesa"] = VisaoDaMesa(m, pessoaId);
            if (!ativa) { o["estado"] = "fora"; o["podeVoltar"] = true; o["penalidade"] = (int)(PenalidadeDaVolta * 100); }
        }
        else if (fila.FindIndex(f => f.PessoaId == pessoaId) is var i and >= 0)
        {
            o["estado"] = "fila";
            o["fila"] = new Dictionary<string, object?> { ["posicao"] = i + 1, ["total"] = fila.Count, ["lugares"] = Lugares };
        }
        else o["estado"] = "fora";
        if (carteiras.TryGetValue(pessoaId, out var c)) { o["saldo"] = c.Saldo; o["ganhos"] = c.Ganhos; }
        o["ranking"] = RankingParaParticipante(pessoaId);
        return o;
    }

    private Dictionary<string, object?> RankingParaParticipante(string pessoaId)
    {
        var r = Ranking();
        var o = new Dictionary<string, object?>
        {
            ["top"] = r.Take(3).Select(l => new Dictionary<string, object?>
                { ["posicao"] = l.Posicao, ["nome"] = l.Nome, ["ganhos"] = l.Ganhos, ["voce"] = l.PessoaId == pessoaId }).ToList(),
        };
        if (r.FirstOrDefault(l => l.PessoaId == pessoaId) is { } eu)
            o["voce"] = new Dictionary<string, object?> { ["posicao"] = eu.Posicao, ["ganhos"] = eu.Ganhos };
        o["total"] = r.Count;
        return o;
    }

    private static string Nome(EstadoDoAssento e) => e.ToString().ToLowerInvariant();
    private static string Nome(Fase f) => f.ToString().ToLowerInvariant();
    private static string Nome(Desfecho d) => d.ToString().ToLowerInvariant();

    private Dictionary<string, object?> VisaoDaMesa(Mesa m, string pessoaId)
    {
        var bancaCartas = m.Banca.Select((c, i) => i == 1 && !m.Revelada ? "??" : c.Codigo).ToList();
        int? bancaTotal = m.Banca.Count == 0 ? null : m.Revelada ? Regras.ValorDaMao(m.Banca).Total : m.Banca[0].Pontos;
        var bancaRotulo = m.Banca.Count > 0 && !m.Revelada && m.Banca[0].Valor == "A" ? "1 / 11" : bancaTotal?.ToString() ?? "";
        var assentos = m.Assentos.Select((a, i) =>
        {
            var v = Regras.ValorDaMao(a.Cartas);
            var d = new Dictionary<string, object?>
            {
                ["nome"] = a.Nome, ["voce"] = a.PessoaId == pessoaId, ["saldo"] = carteiras.GetValueOrDefault(a.PessoaId)?.Saldo ?? 0,
                ["aposta"] = a.Aposta, ["cartas"] = a.Cartas.Select(c => c.Codigo).ToList(), ["total"] = a.Cartas.Count == 0 ? "" : v.Rotulo,
                ["estado"] = Nome(a.Estado), ["ausente"] = a.Ausente, ["castigo"] = a.Castigo, ["participa"] = a.Participa,
                ["dobrou"] = a.Dobrou, ["vez"] = m.Vez == i && m.Fase == Fase.Jogando,
                ["tempoEsgotado"] = a.TempoEsgotado, ["apostaRepetida"] = a.ApostaRepetida,
            };
            if (m.Fase == Fase.Fim && a.Participa) { d["delta"] = a.Delta; d["desfecho"] = a.Desfecho is { } x ? Nome(x) : ""; }
            return d;
        }).ToList();
        var o = new Dictionary<string, object?>
        {
            ["id"] = m.Id, ["rodada"] = m.Rodada, ["fase"] = Nome(m.Fase), ["mensagem"] = m.Mensagem,
            ["banca"] = new Dictionary<string, object?> { ["cartas"] = bancaCartas, ["total"] = bancaTotal ?? 0, ["rotulo"] = bancaRotulo },
            ["assentos"] = assentos,
        };
        if (m.Prazo is { } p) o["restam"] = Math.Max(0, (int)Math.Ceiling((p - Agora()).TotalSeconds));
        var idx = m.Assentos.FindIndex(a => a.PessoaId == pessoaId);
        if (idx >= 0)
        {
            var a = m.Assentos[idx];
            var minha = m.Fase == Fase.Jogando && m.Vez == idx && a.Estado == EstadoDoAssento.Espera;
            o["acoes"] = new Dictionary<string, object?> { ["pedir"] = minha, ["parar"] = minha, ["dobrar"] = minha && PodeDobrar(a, pessoaId) };
            o["podeApostar"] = m.Fase == Fase.Apostando && PodeApostar(a);
            o["apostou"] = a.Aposta;
        }
        return o;
    }
}
