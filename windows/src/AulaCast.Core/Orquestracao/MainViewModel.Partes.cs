using AulaCast.Core.Jogo;
namespace AulaCast.Core;

// Enquetes, 21 e arquivos recebidos (MainViewModel+Enquete/+Jogo/+Recebidos do Mac).

public sealed partial class MainViewModel
{
    // MARK: Enquetes (ADR-011): estado e regras no gerenciador; aqui, a ligação com a rede e a tela.

    private string? recadoDaEnquete;
    /// Recado do painel de enquete.
    public string? RecadoDaEnquete { get => recadoDaEnquete; set => Definir(ref recadoDaEnquete, value); }
    /// Rascunho do formulário (sobrevive à troca de aba).
    public RascunhoDaEnquete RascunhoDaEnquete { get; set; } = new();
    /// No máximo um `POLL_RESULT` por segundo para a turma toda.
    public EspacadorDeEnvio EspacadorDeResultados { get; set; } = new(1);

    /// Abre uma enquete; devolve o erro de validação, ou `null` se abriu.
    public ErroDaEnquete? AbrirEnquete(string pergunta, IEnumerable<string> opcoes, bool multipla, bool anonima)
    {
        var r = Enquetes.Abrir(pergunta, opcoes, multipla, anonima);
        if (!r.Ok) return r.Erro;
        RecadoDaEnquete = null;
        PublicarEnqueteNoServidor();
        ServerService.SendPollMessage("POLL_OPENED", r.Valor!.PayloadDeAbertura, null);
        return null;
    }

    /// Encerra a enquete pelo id (sem id, a aberta mais nova) e entrega o resultado a todos.
    public void EncerrarEnquete(string? id = null)
    {
        var alvo = id ?? Enquetes.Abertas.FirstOrDefault()?.Id;
        if (alvo == null || Enquetes.Encerrar(alvo) is not { } e) return;
        RecadoDaEnquete = null;
        EnviarEncerramento(e);
        PublicarEnqueteNoServidor();
    }

    internal List<Enquete> EncerrarEnquetesDaTransmissao()
    {
        foreach (var e in Enquetes.EncerrarTodas()) EnviarEncerramento(e);
        RecadoDaEnquete = null;
        PublicarEnqueteNoServidor();
        return Enquetes.RetirarParaSalvar();
    }

    /// Quem faz parte de uma enquete aberta (votou ou ainda pode votar) sobrevive ao reset do ledger.
    internal ISet<string> PrepararEnquetesParaNovaTransmissao()
    {
        var abertas = Enquetes.Abertas;
        if (abertas.Count == 0)
        {
            ServerService.PublishPolls(new());
            return new HashSet<string>();
        }
        var todos = Ledger.Todos();
        var ids = new HashSet<string>();
        foreach (var e in abertas)
        {
            ids.UnionWith(e.Votos.Keys);
            ids.UnionWith(e.Turma(todos).NaoVotaram.Select(r => r.PessoaId));
        }
        return ids;
    }

    private void SalvarEnquetesAoFecharSala()
    {
        var lista = EncerrarEnquetesDaTransmissao();
        if (lista.Count == 0) return;
        UltimaGravacao = GravarEnquetes(lista, DateTime.Now);
    }

    internal void PublicarEnqueteNoServidor() =>
        ServerService.PublishPolls(Enquetes.ParaConexao.Select(e => e.SnapshotParaConexao).ToList());

    private void ReceberVoto(string clientId, string pollId, IReadOnlyList<string> options)
    {
        if (Ledger.PessoaId(clientId) is not { } pessoa || Ledger.Resumo(clientId)?.Nome is not { Length: > 0 } nome) return;
        var r = Enquetes.Votar(pessoa, nome, pollId, options);
        if (r.Ok)
        {
            var agora = EspacadorDeResultados.Pedir(EspalharResultados);
            if (!agora) EnviarResultado("POLL_RESULT", r.Valor!, clientId);
        }
        else
        {
            // O navegador estava defasado: encerrada devolve o resultado; desconhecida, a abertura certa.
            EnviarEstadoDaEnquete(clientId, pollId, r.Erro == VotoRecusado.EnqueteDiferente);
        }
    }

    private void EspalharResultados()
    {
        foreach (var e in Enquetes.Abertas)
            foreach (var c in ClientManager.IdentifiedClients)
                if (Ledger.PessoaId(c.Id) is { } p && e.Votos.ContainsKey(p)) EnviarResultado("POLL_RESULT", e, c.Id);
    }

    internal void EnviarEstadoDaEnquete(string clientId, string? pollId = null, bool reenviarAbertura = false)
    {
        if (pollId != null && Enquetes.Realizadas.FirstOrDefault(x => x.Id == pollId) is { Aberta: false } encerrada)
        {
            EnviarResultado("POLL_CLOSED", encerrada, clientId);
            return;
        }
        if (reenviarAbertura)
        {
            foreach (var e in Enquetes.Abertas) ServerService.SendPollMessage("POLL_OPENED", e.PayloadDeAbertura, clientId);
            return;
        }
        if (pollId != null) return;
        foreach (var e in Enquetes.ParaConexao.Where(e => !e.Aberta)) EnviarResultado("POLL_CLOSED", e, clientId);
    }

    private void EnviarEncerramento(Enquete e)
    {
        foreach (var c in ClientManager.IdentifiedClients) EnviarResultado("POLL_CLOSED", e, c.Id);
    }

    private void EnviarResultado(string tipo, Enquete e, string clientId) =>
        ServerService.SendPollMessage(tipo, e.PayloadDeResultado, clientId);

    // MARK: 21 da sala de espera (ADR-013)

    /// Agenda uma ação na tela depois de `segundos` (a tolerância da queda); os testes trocam.
    public Action<double, Action> AgendarNoJogo { get; set; } = (s, a) => Despachante.Depois(s, a);
    public const double ToleranciaDaQueda = 45;

    /// O anfitrião só liga o jogo fora da transmissão ao vivo (na espera ou na pausa).
    public bool PodeLigarOJogo => !IsStreaming || IsPaused;

    private void LigarJogo()
    {
        Jogo.AoMudar = EnviarEstadoDoJogo;
        Jogo.PropertyChanged += (_, e) => Avisar(e.PropertyName);
    }

    private void EnviarEstadoDoJogo(ISet<string> pessoas)
    {
        foreach (var c in ClientManager.IdentifiedClients)
            if (Ledger.PessoaId(c.Id) is { } p && pessoas.Contains(p))
                ServerService.SendGameMessage("GAME_STATE", Jogo.Visao(p), c.Id);
    }

    public void DefinirJogoHabilitado(bool ligado)
    {
        if (ligado && !PodeLigarOJogo) return;
        Jogo.DefinirHabilitado(ligado);
        EnviarEstadoDoJogoATodos();
    }

    private void EnviarEstadoDoJogoATodos()
    {
        foreach (var c in ClientManager.IdentifiedClients)
            if (Ledger.PessoaId(c.Id) is { } p) ServerService.SendGameMessage("GAME_STATE", Jogo.Visao(p), c.Id);
    }

    private void EnviarEstadoDoJogoAoIdentificar(string clientId)
    {
        if (Ledger.PessoaId(clientId) is { } p) ServerService.SendGameMessage("GAME_STATE", Jogo.Visao(p), clientId);
    }

    private void EncerrarJogoDaTransmissao()
    {
        Jogo.DefinirHabilitado(false);
        Jogo.EncerrarTudo();
        EnviarEstadoDoJogoATodos();
    }

    private void ReligarJogoDaSalaDeEspera()
    {
        Jogo.DefinirHabilitado(true);
        EnviarEstadoDoJogoATodos();
    }

    private void ReiniciarJogoDaAula() => Jogo.NovaAula();

    /// Quem caiu no meio da mão tem `ToleranciaDaQueda` segundos para voltar antes de sair da mesa.
    private void JogoConexaoCaiu(string? pessoaId)
    {
        if (pessoaId is not { } p || !Jogo.EstaNoJogo(p) || PessoaConectada(p)) return;
        AgendarNoJogo(ToleranciaDaQueda, () =>
        {
            if (!PessoaConectada(p)) Jogo.Sair(p);
        });
    }

    private bool PessoaConectada(string p) => ClientManager.IdentifiedClients.Any(c => Ledger.PessoaId(c.Id) == p);

    private void ReceberJogada(string clientId, string tipo, int? valor, string? acao)
    {
        if (Ledger.PessoaId(clientId) is not { } pessoa || Ledger.Resumo(clientId)?.Nome is not { Length: > 0 } nome) return;
        // Ao vivo a sala não joga (pausada, joga se o anfitrião ligou): só reenvia o estado.
        if (IsStreaming && !IsPaused) { EnviarEstadoDoJogoAoIdentificar(clientId); return; }
        switch (tipo)
        {
            case "GAME_JOIN": Jogo.Entrar(pessoa, nome); break;
            case "GAME_LEAVE": Jogo.Sair(pessoa); break;
            case "GAME_BET": if (valor is { } v) Jogo.Apostar(pessoa, v); break;
            case "GAME_ACTION":
                switch (acao)
                {
                    case "hit": Jogo.Jogar(pessoa, JogoManagerService.Jogada.Pedir); break;
                    case "stand": Jogo.Jogar(pessoa, JogoManagerService.Jogada.Parar); break;
                    case "double": Jogo.Jogar(pessoa, JogoManagerService.Jogada.Dobrar); break;
                }
                break;
        }
        // Sempre devolve o estado a quem jogou: recusa silenciosa não deixa a tela defasada.
        EnviarEstadoDoJogoAoIdentificar(clientId);
    }

    // MARK: Arquivos recebidos dos participantes (ADR-013)

    private bool recebimentoLigado = true;
    private long limiteDeRecebimento = UploadReceiverService.LimitePadrao;
    private List<ArquivoRecebido> arquivosRecebidos = new();
    private List<EnvioEmAndamento> enviosEmAndamento = new();
    private string? recadoDosRecebidos;

    /// O anfitrião aceita arquivos dos participantes (ligado por padrão, teto de 10 MB).
    public bool RecebimentoLigado { get => recebimentoLigado; set { recebimentoLigado = value; Avisar(); AplicarRecebimentoNoServidor(); } }
    public long LimiteDeRecebimento { get => limiteDeRecebimento; set { limiteDeRecebimento = value; Avisar(); AplicarRecebimentoNoServidor(); } }
    /// Do mais novo para o mais antigo.
    public IReadOnlyList<ArquivoRecebido> ArquivosRecebidos => arquivosRecebidos;
    /// Envios ainda chegando (cartões "Recebendo…").
    public IReadOnlyList<EnvioEmAndamento> EnviosEmAndamento => enviosEmAndamento;
    public string? RecadoDosRecebidos { get => recadoDosRecebidos; set => Definir(ref recadoDosRecebidos, value); }
    public string PastaDosRecebidos { get; set; } = PastasDoApp.Recebidos;

    private void AplicarRecebimentoNoServidor() =>
        ServerService.ConfigurarRecebimento(recebimentoLigado, limiteDeRecebimento, PastaDosRecebidos);

    private void LigarRecebimento()
    {
        ServerService.OnArquivoRecebido = a => Despachante.NaTela(() => RegistrarRecebido(a));
        ServerService.OnEnvioEmAndamento = e => Despachante.NaTela(() => RegistrarAndamento(e));
        AplicarRecebimentoNoServidor();
    }

    internal void RegistrarAndamento(EnvioEmAndamento envio)
    {
        var i = enviosEmAndamento.FindIndex(x => x.Id == envio.Id);
        if (!envio.Andando) { if (i >= 0) enviosEmAndamento.RemoveAt(i); }
        else if (i >= 0) enviosEmAndamento[i] = envio;
        else enviosEmAndamento.Add(envio);
        Avisar(nameof(EnviosEmAndamento));
    }

    internal void RegistrarRecebido(ArquivoRecebido arquivo)
    {
        arquivosRecebidos.Insert(0, arquivo);
        Avisar(nameof(ArquivosRecebidos));
    }

    /// Copia os recebidos para a pasta escolhida pelo anfitrião, sem sobrescrever nada.
    /// `nomeFixo` vale para "Salvar como" de um arquivo só.
    public void CopiarRecebidos(IEnumerable<ArquivoRecebido> lista, string pasta, string? nomeFixo = null)
    {
        var falhas = 0;
        foreach (var a in lista)
        {
            try { File.Copy(a.Caminho, UploadReceiverService.CaminhoLivre(pasta, nomeFixo ?? a.Nome)); }
            catch { falhas++; }
        }
        RecadoDosRecebidos = falhas == 0 ? null : $"Não foi possível salvar {falhas} {(falhas == 1 ? "arquivo" : "arquivos")}";
    }
}
