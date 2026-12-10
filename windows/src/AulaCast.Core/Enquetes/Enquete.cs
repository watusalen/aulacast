namespace AulaCast.Core;

/// Uma alternativa da enquete. O `Id` trafega no fio (`o0`, `o1`...), nunca o texto.
public sealed record OpcaoDaEnquete(string Id, string Texto);

public enum EstadoDaEnquete { Aberta, Encerrada }

/// Quem votou (só o número) e quem não votou (com perfil).
public sealed record TurmaDaEnquete(int Votaram, IReadOnlyList<AttendanceSummary> NaoVotaram)
{
    public int Total => Votaram + NaoVotaram.Count;
}

/// Uma enquete (ADR-011): pergunta, 2 a 6 opções, um voto por PESSOA. No Swift é um valor (struct);
/// aqui cada mudança produz uma cópia nova (`Copiar`), para a tela nunca ver um objeto pela metade.
public sealed class Enquete
{
    public string Id { get; }
    public string Pergunta { get; }
    public IReadOnlyList<OpcaoDaEnquete> Opcoes { get; }
    public bool Multipla { get; }
    public bool Anonima { get; }
    public EstadoDaEnquete Estado { get; internal set; } = EstadoDaEnquete.Aberta;
    public DateTime AbertaEm { get; internal set; } = DateTime.Now;
    public DateTime? EncerradaEm { get; internal set; }
    /// `pessoaId` -> ids das opções (nunca vazio).
    public Dictionary<string, List<string>> Votos { get; private set; } = new();
    /// `pessoaId` -> nome na hora do voto. Só em enquete nominal.
    public Dictionary<string, string> Nomes { get; private set; } = new();
    internal Dictionary<string, int> Ordem { get; private set; } = new();

    public Enquete(string id, string pergunta, IReadOnlyList<OpcaoDaEnquete> opcoes, bool multipla, bool anonima)
    {
        Id = id; Pergunta = pergunta; Opcoes = opcoes; Multipla = multipla; Anonima = anonima;
    }

    internal Enquete Copiar() => new(Id, Pergunta, Opcoes, Multipla, Anonima)
    {
        Estado = Estado, AbertaEm = AbertaEm, EncerradaEm = EncerradaEm,
        Votos = Votos.ToDictionary(kv => kv.Key, kv => kv.Value.ToList()),
        Nomes = new(Nomes), Ordem = new(Ordem),
    };

    public bool Aberta => Estado == EstadoDaEnquete.Aberta;
    public int Votantes => Votos.Count;
    public string Tipo => Multipla ? "Múltipla escolha" : "Escolha única";
    public static string Fio(EstadoDaEnquete e) => e == EstadoDaEnquete.Aberta ? "open" : "closed";

    public Dictionary<string, int> Totais
    {
        get
        {
            var t = Opcoes.ToDictionary(o => o.Id, _ => 0);
            foreach (var escolhidas in Votos.Values)
                foreach (var o in escolhidas) t[o] = t.GetValueOrDefault(o) + 1;
            return t;
        }
    }

    public int Percentual(int contagem) =>
        Votantes == 0 ? 0 : (int)Math.Round((double)contagem / Votantes * 100, MidpointRounding.AwayFromZero);

    public string Escolha(string pessoaId)
    {
        var ids = (Votos.GetValueOrDefault(pessoaId) ?? new()).ToHashSet();
        return string.Join(", ", Opcoes.Where(o => ids.Contains(o.Id)).Select(o => o.Texto));
    }

    /// `POLL_OPENED`: nunca leva voto de ninguém.
    public Dictionary<string, object?> PayloadDeAbertura => new()
    {
        ["id"] = Id, ["question"] = Pergunta,
        ["options"] = Opcoes.Select(o => new Dictionary<string, object?> { ["id"] = o.Id, ["text"] = o.Texto }).ToList(),
        ["multiple"] = Multipla, ["anonymous"] = Anonima,
    };

    /// `POLL_RESULT` / `POLL_CLOSED`: totais e quantos votaram, nunca o voto de ninguém.
    public Dictionary<string, object?> PayloadDeResultado => new() { ["id"] = Id, ["totals"] = Totais, ["voters"] = Votantes };

    /// O que vai no `CONNECTED`: aberta sem totais; encerrada com totais.
    public Dictionary<string, object?> SnapshotParaConexao
    {
        get
        {
            var s = PayloadDeAbertura;
            s["state"] = Fio(Estado);
            if (!Aberta) { s["totals"] = Totais; s["voters"] = Votantes; }
            return s;
        }
    }

    /// Quem fazia parte da turma enquanto a enquete esteve aberta, por PESSOA.
    public TurmaDaEnquete Turma(IEnumerable<AttendanceSummary> resumos, DateTime? agora = null)
    {
        var fim = EncerradaEm ?? agora ?? DateTime.Now;
        var naoVotaram = resumos.Where(r => !Votos.ContainsKey(r.PessoaId)
            && r.Conexoes.Any(c => c.EntrouAs <= fim && (c.SaiuAs ?? DateTime.MaxValue) >= AbertaEm)).ToList();
        return new TurmaDaEnquete(Votantes, naoVotaram);
    }
}

/// O que o anfitrião já digitou no formulário da enquete.
public sealed class RascunhoDaEnquete
{
    public sealed class Campo
    {
        public Guid Id { get; } = Guid.NewGuid();
        public string Texto { get; set; } = "";
    }
    public string Pergunta { get; set; } = "";
    public List<Campo> Campos { get; set; } = new() { new Campo(), new Campo() };
    public bool Multipla { get; set; }
    public bool Anonima { get; set; }
}

public enum ErroDaEnquete { SemPergunta, PerguntaLonga, PoucasOpcoes, MuitasOpcoes, OpcaoLonga, OpcoesRepetidas, MuitasAbertas }

public enum VotoRecusado { SemEnqueteAberta, EnqueteDiferente, OpcaoInvalida, QuantidadeInvalida }

public static class ErroDaEnqueteExt
{
    public static string Mensagem(this ErroDaEnquete e) => e switch
    {
        ErroDaEnquete.SemPergunta => "Escreva a pergunta",
        ErroDaEnquete.PerguntaLonga => $"A pergunta pode ter até {EnqueteManagerService.MaxPergunta} caracteres",
        ErroDaEnquete.PoucasOpcoes => $"Preencha pelo menos {EnqueteManagerService.MinOpcoes} opções",
        ErroDaEnquete.MuitasOpcoes => $"Use no máximo {EnqueteManagerService.MaxOpcoes} opções",
        ErroDaEnquete.OpcaoLonga => $"Cada opção pode ter até {EnqueteManagerService.MaxOpcao} caracteres",
        ErroDaEnquete.OpcoesRepetidas => "As opções precisam ser diferentes",
        _ => $"Já há {EnqueteManagerService.MaxAbertas} enquetes abertas. Encerre uma para abrir outra",
    };
}

/// Resultado de operação que pode falhar com um erro conhecido (o `Result` do Swift).
public readonly record struct Resultado<T, E>(T? Valor, E? Erro, bool Ok)
{
    public static Resultado<T, E> Sucesso(T v) => new(v, default, true);
    public static Resultado<T, E> Falha(E e) => new(default, e, false);
}

/// Estado e regras das enquetes (`EnqueteManagerService`), sem rede.
public sealed class EnqueteManagerService : Observavel
{
    public const int MaxPergunta = 140, MaxOpcao = 60, MinOpcoes = 2, MaxOpcoes = 6, MaxRealizadas = 50, MaxAbertas = 5;

    private readonly List<Enquete> realizadas = new();
    /// Da mais nova para a mais antiga (cards do painel).
    public IReadOnlyList<Enquete> Realizadas => realizadas;
    public Enquete? Atual => realizadas.FirstOrDefault();
    public List<Enquete> Abertas => realizadas.Where(e => e.Aberta).ToList();
    public List<Enquete> ParaConexao { get { var a = Abertas; return a.Count == 0 ? (Atual is { } x ? new() { x } : new()) : a; } }
    private List<Enquete> historico = new();
    public IReadOnlyList<Enquete> Historico => historico;
    public Func<string, string> ResolverId { get; set; }
    public bool TemEnqueteAberta => realizadas.Any(e => e.Aberta);

    public EnqueteManagerService(Func<string, string>? resolverId = null) { ResolverId = resolverId ?? (x => x); }

    public Resultado<Enquete, ErroDaEnquete> Abrir(string pergunta, IEnumerable<string> opcoes, bool multipla, bool anonima, string? id = null)
    {
        var texto = Texto.Aparar(pergunta);
        var itens = opcoes.Select(Texto.Aparar).Where(o => o.Length > 0).ToList();
        ErroDaEnquete? erro =
            texto.Length == 0 ? ErroDaEnquete.SemPergunta
            : Texto.Comprimento(texto) > MaxPergunta ? ErroDaEnquete.PerguntaLonga
            : itens.Count < MinOpcoes ? ErroDaEnquete.PoucasOpcoes
            : itens.Count > MaxOpcoes ? ErroDaEnquete.MuitasOpcoes
            : itens.Any(o => Texto.Comprimento(o) > MaxOpcao) ? ErroDaEnquete.OpcaoLonga
            : itens.Select(o => o.ToLowerInvariant()).Distinct().Count() != itens.Count ? ErroDaEnquete.OpcoesRepetidas
            : Abertas.Count >= MaxAbertas ? ErroDaEnquete.MuitasAbertas
            : null;
        if (erro is { } e) return Resultado<Enquete, ErroDaEnquete>.Falha(e);
        var nova = new Enquete(id ?? Guid.NewGuid().ToString().ToUpperInvariant(), texto,
            itens.Select((t, i) => new OpcaoDaEnquete($"o{i}", t)).ToList(), multipla, anonima);
        Guardar(nova);
        historico.Add(nova);
        return Resultado<Enquete, ErroDaEnquete>.Sucesso(nova);
    }

    public Resultado<Enquete, VotoRecusado> Votar(string pessoaId, string nome, string enqueteId, IReadOnlyList<string> ids)
    {
        var achada = realizadas.FirstOrDefault(x => x.Id == enqueteId);
        if (achada == null) return Resultado<Enquete, VotoRecusado>.Falha(VotoRecusado.EnqueteDiferente);
        if (!achada.Aberta) return Resultado<Enquete, VotoRecusado>.Falha(VotoRecusado.SemEnqueteAberta);
        var validas = achada.Opcoes.Select(o => o.Id).ToHashSet();
        if (!ids.All(validas.Contains)) return Resultado<Enquete, VotoRecusado>.Falha(VotoRecusado.OpcaoInvalida);
        if (ids.Distinct().Count() != ids.Count || !(achada.Multipla ? ids.Count >= 1 && ids.Count <= achada.Opcoes.Count : ids.Count == 1))
            return Resultado<Enquete, VotoRecusado>.Falha(VotoRecusado.QuantidadeInvalida);
        var e = achada.Copiar();
        Consolidar(e);
        e.Votos[pessoaId] = ids.ToList();
        e.Ordem[pessoaId] = (e.Ordem.Count == 0 ? 0 : e.Ordem.Values.Max()) + 1;
        if (e.Anonima) e.Nomes.Clear(); else e.Nomes[pessoaId] = nome;
        Guardar(e);
        return Resultado<Enquete, VotoRecusado>.Sucesso(e);
    }

    public Enquete? Encerrar(string id, DateTime? agora = null)
    {
        var achada = realizadas.FirstOrDefault(x => x.Id == id);
        if (achada is not { Aberta: true }) return null;
        var e = achada.Copiar();
        Consolidar(e);
        e.Estado = EstadoDaEnquete.Encerrada;
        e.EncerradaEm = agora ?? DateTime.Now;
        Guardar(e);
        return e;
    }

    /// Encerra todas as abertas, da mais antiga para a mais nova.
    public List<Enquete> EncerrarTodas() =>
        Enumerable.Reverse(Abertas).Select(e => Encerrar(e.Id)).OfType<Enquete>().ToList();

    public void ConsolidarVotos()
    {
        foreach (var original in Abertas)
        {
            var e = original.Copiar();
            if (Consolidar(e)) Guardar(e);
        }
    }

    /// Devolve se mudou algo.
    private bool Consolidar(Enquete e)
    {
        var mudou = false;
        foreach (var velho in e.Votos.Keys.ToList())
        {
            var novo = ResolverId(velho);
            if (novo == velho || !e.Votos.Remove(velho, out var voto)) continue;
            mudou = true;
            e.Ordem.Remove(velho, out var ordem);
            e.Nomes.Remove(velho, out var nome);
            if (!e.Votos.ContainsKey(novo) || e.Ordem.GetValueOrDefault(novo) < ordem)
            {
                e.Votos[novo] = voto;
                e.Ordem[novo] = ordem;
                if (nome != null) e.Nomes[novo] = nome;
            }
        }
        return mudou;
    }

    public List<Enquete> RetirarParaSalvar()
    {
        var h = historico;
        historico = new();
        return h;
    }

    private void Guardar(Enquete e)
    {
        var i = realizadas.FindIndex(x => x.Id == e.Id);
        if (i >= 0) realizadas[i] = e;
        else
        {
            realizadas.Insert(0, e);
            if (realizadas.Count > MaxRealizadas)
            {
                var j = realizadas.FindLastIndex(x => !x.Aberta);
                if (j >= 0) realizadas.RemoveAt(j);
            }
        }
        var h = historico.FindLastIndex(x => x.Id == e.Id);
        if (h >= 0) historico[h] = e;
        Avisar(nameof(Realizadas));
    }
}

/// No máximo um envio por `Intervalo`, com o último pedido sempre saindo (ADR-011).
public sealed class EspacadorDeEnvio
{
    public double Intervalo { get; }
    public Func<DateTime> Agora { get; set; } = () => DateTime.Now;
    /// Agenda `acao` depois de `segundos`. Padrão: um temporizador que volta pelo `Despachante` do núcleo.
    public Action<double, Action> Agendar { get; set; }
    private DateTime ultimo = DateTime.MinValue;
    private Action? pendente;
    private bool aguardando;

    public EspacadorDeEnvio(double intervalo = 1)
    {
        Intervalo = intervalo;
        Agendar = (espera, acao) => Despachante.Depois(espera, acao);
    }

    public bool Pedir(Action acao)
    {
        var passou = (Agora() - ultimo).TotalSeconds;
        if (passou >= Intervalo && !aguardando) { ultimo = Agora(); acao(); return true; }
        pendente = acao;
        if (aguardando) return false;
        aguardando = true;
        Agendar(Math.Max(0, Intervalo - passou), Disparar);
        return false;
    }

    public void Reiniciar() { pendente = null; ultimo = DateTime.MinValue; }

    private void Disparar()
    {
        aguardando = false;
        ultimo = Agora();
        var acao = pendente;
        pendente = null;
        acao?.Invoke();
    }
}
