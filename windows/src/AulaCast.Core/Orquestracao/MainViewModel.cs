using AulaCast.Core.Jogo;
using System.ComponentModel;
using System.Text;

namespace AulaCast.Core;

/// Aviso não modal (snackbar) sobre o que foi salvo ao encerrar a transmissão (RF-21).
/// `Arquivo` abre "Mostrar no Explorador"; `null` quando falhou.
public sealed record AvisoDaChamada(string Texto, string? Arquivo);

/// Estado compartilhado entre a tela e a thread da captura (`StreamRuntimeState`), protegido por trava.
public sealed class StreamRuntimeState
{
    private readonly object trava = new();
    private bool pausada;
    private DateTime ultimaPrevia = DateTime.MinValue;
    public Func<DateTime> Agora { get; set; } = () => DateTime.UtcNow;

    public bool IsPaused { get { lock (trava) return pausada; } }
    public void SetPaused(bool valor) { lock (trava) pausada = valor; }

    /// A prévia local fica em ~2 fps: é só um retorno para o anfitrião e não deve competir com a transmissão.
    public bool ShouldUpdatePreview()
    {
        lock (trava)
        {
            var agora = Agora();
            if ((agora - ultimaPrevia).TotalSeconds <= 0.5) return false;
            ultimaPrevia = agora;
            return true;
        }
    }

    public void Reset() { lock (trava) { pausada = false; ultimaPrevia = DateTime.MinValue; } }
}

/// Última configuração vista, para o arquivo de métricas registrar só o que mudou.
internal readonly record struct ConfiguracaoDeMetricas(string Resolucao, int Fps, string Fonte, int Ocultos);

/// O cérebro do app do anfitrião (`MainViewModel` do Mac): liga captura, codificadores, servidor e
/// gerenciadores à tela. Todos os métodos públicos rodam na thread da tela; os eventos do servidor
/// chegam de outras threads e voltam a ela pelo `Despachante`.
public sealed partial class MainViewModel : Observavel,
    IChatObserver, IHandRaiseObserver, IStudentPresenceObserver, IClientObserver, IPollObserver, IGameObserver,
    IReceptorDeQuadros, IObservadorDaCaptura
{
    // MARK: Estado da tela

    private bool isStreaming, isPaused, isRoomOpen, isSessionOpen, isStarting, isStopping, needsPermission;
    private string serverURLString = "http://127.0.0.1:8080";
    private string? mdnsHostname, streamErrorMessage, sharedFilesNotice, alunoAberto;
    private DateTime? streamStartedAt;
    private byte[]? latestPreviewImage;
    private int studentMessagesReceived;
    private List<SharedFile> sharedFiles = new();
    private Dictionary<string, FileDownloadStats> fileDownloadStats = new();

    public bool IsStreaming { get => isStreaming; private set { if (Definir(ref isStreaming, value)) Avisar(nameof(PodeLigarOJogo)); } }
    public bool IsPaused { get => isPaused; private set { if (Definir(ref isPaused, value)) Avisar(nameof(PodeLigarOJogo)); } }
    /// Sala de espera aberta: servidor, anúncio e nome `.local` no ar (ADR-010).
    public bool IsRoomOpen { get => isRoomOpen; private set { if (Definir(ref isRoomOpen, value)) Avisar(nameof(DisplayAddress)); } }
    /// Há uma transmissão em andamento ou interrompida: começou e ninguém a encerrou.
    public bool IsSessionOpen { get => isSessionOpen; private set => Definir(ref isSessionOpen, value); }
    /// Um início em andamento: o botão fica desabilitado (um duplo clique criava duas capturas).
    public bool IsStarting { get => isStarting; private set => Definir(ref isStarting, value); }
    /// A tela já mostra tudo parado, mas a limpeza ainda corre: "Iniciar" fica bloqueado até ela acabar.
    public bool IsStopping { get => isStopping; private set => Definir(ref isStopping, value); }
    public string ServerURLString { get => serverURLString; private set { if (Definir(ref serverURLString, value)) Avisar(nameof(DisplayAddress)); } }
    /// Nome `.local` confirmado pelo mDNS, sem a porta; `null` até confirmar.
    public string? MdnsHostname { get => mdnsHostname; private set { if (Definir(ref mdnsHostname, value)) Avisar(nameof(DisplayAddress)); } }
    /// Erro que derrubou a transmissão ou impede a sala de abrir.
    public string? StreamErrorMessage { get => streamErrorMessage; set => Definir(ref streamErrorMessage, value); }
    public bool NeedsScreenRecordingPermission { get => needsPermission; set => Definir(ref needsPermission, value); }
    public DateTime? StreamStartedAt { get => streamStartedAt; private set => Definir(ref streamStartedAt, value); }
    /// Último JPEG transmitido, para a prévia do anfitrião.
    public byte[]? LatestPreviewImage { get => latestPreviewImage; private set => Definir(ref latestPreviewImage, value); }
    /// Mensagens de participantes desde que o app abriu (contador de não lidas).
    public int StudentMessagesReceived { get => studentMessagesReceived; private set => Definir(ref studentMessagesReceived, value); }
    public IReadOnlyList<SharedFile> SharedFiles => sharedFiles;
    public IReadOnlyDictionary<string, FileDownloadStats> FileDownloadStatsPorArquivo => fileDownloadStats;
    public string? SharedFilesNotice { get => sharedFilesNotice; set => Definir(ref sharedFilesNotice, value); }
    /// Pessoa com o perfil aberto (id do ledger); continua aberto se ela sair.
    public string? AlunoAberto { get => alunoAberto; set => Definir(ref alunoAberto, value); }

    private string SufixoDaPorta => ServerService.Port == 80 ? "" : $":{ServerService.Port}";

    /// O endereço como a turma digita: o nome confirmado pelo mDNS com a sala aberta, senão o IP.
    public string DisplayAddress => IsRoomOpen && MdnsHostname is { } nome
        ? nome + SufixoDaPorta
        : ServerURLString.Replace("http://", "");

    private bool isChatEnabled = true, isStudentChatVisibleToClass;

    /// Desligar o chat avisa a turma na hora: o campo fica inativo na tela dela.
    public bool IsChatEnabled
    {
        get => isChatEnabled;
        set
        {
            isChatEnabled = value;
            Avisar();
            ServerService.IsChatEnabled = value;
            ServerService.BroadcastControlMessage("CHAT_STATE", new Dictionary<string, string> { ["enabled"] = value ? "true" : "false" });
            RegistrarEventoDoChat();
        }
    }

    /// Desligado por padrão: mensagem de participante fica só com o anfitrião.
    public bool IsStudentChatVisibleToClass
    {
        get => isStudentChatVisibleToClass;
        set
        {
            isStudentChatVisibleToClass = value;
            Avisar();
            ServerService.IsStudentChatVisibleToClass = value;
            ServerService.BroadcastControlMessage("CHAT_VISIBILITY", new Dictionary<string, string> { ["visible"] = value ? "true" : "false" });
            RegistrarEventoDoChat();
        }
    }

    // MARK: Serviços

    public ICapturaDeTela CaptureService { get; }
    public ICodificadorDeVideo EncoderService { get; }
    public IServidorDeRede ServerService { get; }
    public IAnuncioDeServico AdvertiserService { get; }
    public IAtividadeDoSistema SystemActivity { get; }
    public IPermissaoDeTela Permission { get; }
    private readonly INomeNaRede mdnsService;
    private readonly ICodificadorH264 h264EncoderService;
    private readonly FMP4Packager fmp4Packager = new();

    public ChatManagerService ChatManager { get; }
    public ClientManagerService ClientManager { get; }
    public AttendanceLedger Ledger { get; }
    public EnqueteManagerService Enquetes { get; }
    public JogoManagerService Jogo { get; } = new();
    public StreamRuntimeState StreamState { get; } = new();

    /// Pastas de saída; os testes trocam por temporárias.
    public string PastaDasChamadas { get; set; } = PastasDoApp.Chamadas;
    public string PastaDasEnquetes { get; set; } = PastasDoApp.Enquetes;

    /// Espera, em segundos, antes de cada nova tentativa de abrir a sala; a última vale para as seguintes.
    public double[] EsperasParaReabrirSala { get; set; } = { 5, 10, 30 };

    private bool pausadoPorqueAJanelaSumiu, jaPediuPermissao, chamadaJaSalva;
    private string? ipDoNome, recadoDaSala;
    private CancellationTokenSource? reaberturaDaSala;
    private ConfiguracaoDeMetricas configAnterior = new("", 0, "monitor", 0);
    private readonly CaixaDeConfiguracao caixaDeConfiguracao = new();

    public MainViewModel(
        ICapturaDeTela captureService,
        ICodificadorDeVideo encoderService,
        IServidorDeRede serverService,
        IAnuncioDeServico? advertiserService = null,
        IAtividadeDoSistema? systemActivity = null,
        IPermissaoDeTela? permission = null,
        INomeNaRede? hostnameService = null,
        ICodificadorH264? h264Encoder = null,
        ChatManagerService? chatManager = null,
        ClientManagerService? clientManager = null,
        AttendanceLedger? ledger = null,
        EnqueteManagerService? enquetes = null)
    {
        CaptureService = captureService;
        EncoderService = encoderService;
        ServerService = serverService;
        AdvertiserService = advertiserService ?? new SemAnuncio();
        SystemActivity = systemActivity ?? new AtividadeNula();
        Permission = permission ?? new PermissaoConcedida();
        mdnsService = hostnameService ?? new NomeNulo();
        h264EncoderService = h264Encoder ?? new SemCodificadorH264();
        ChatManager = chatManager ?? new ChatManagerService();
        ClientManager = clientManager ?? new ClientManagerService();
        Ledger = ledger ?? new AttendanceLedger();
        Enquetes = enquetes ?? new EnqueteManagerService();
        var l = Ledger;
        Enquetes.ResolverId = id => l.IdAtual(id);
        LigarJogo();
        LigarRecebimento();

        // Mudanças dos gerenciadores chegam à tela como mudança do view model.
        ChatManager.PropertyChanged += (_, e) => Avisar(e.PropertyName);
        ClientManager.PropertyChanged += (_, _) => Avisar(nameof(LinhasDosAlunos));
        Enquetes.PropertyChanged += (_, e) => Avisar(e.PropertyName);

        CaptureService.FrameReceiver = this;
        CaptureService.LifecycleObserver = this;
        EncoderService.OutputReceiver = DidReceiveEncodedFrame;
        h264EncoderService.OutputReceiver = fmp4Packager.DidReceiveAccessUnit;
        h264EncoderService.FramesPerSecond = captureService.FrameRate;
        fmp4Packager.OutputReceiver = DidReceiveFragment;
        fmp4Packager.OnReset = () => h264EncoderService.Reset();
        ServerService.OnVideoViewerNeedsKeyFrame = () => h264EncoderService.ForceNextKeyFrame();
        ServerService.ChatObserver = this;
        ServerService.PresenceObserver = this;
        ServerService.ClientObserver = this;
        ServerService.HandRaiseObserver = this;
        ServerService.PollObserver = this;
        ServerService.GameObserver = this;
        ServerService.IsChatEnabled = isChatEnabled;
        ServerService.IsStudentChatVisibleToClass = isStudentChatVisibleToClass;
        mdnsService.OnHostnameChange = nome => Despachante.NaTela(() =>
        {
            RegistrarEventoDoMDNS(nome);
            MdnsHostname = nome;
        });
        CaptureService.PropertyChanged += (_, _) => Despachante.NaTela(RegistrarMudancaDeConfiguracao);
        ServerService.OnFailure = mensagem => Despachante.NaTela(() => ServerDidFail(mensagem));
        ServerService.OnFileDownloadUpdate = estatisticas => Despachante.NaTela(() =>
        {
            // Um download que termina depois de o arquivo sair da lista não o traz de volta.
            if (!sharedFiles.Any(f => f.Id == estatisticas.FileId)) return;
            fileDownloadStats[estatisticas.FileId] = estatisticas;
            Avisar(nameof(FileDownloadStatsPorArquivo));
        });
        UpdateServerURL();
    }

    // MARK: Perfil e lista

    public void AbrirPerfil(string clientId)
    {
        if (Ledger.PessoaId(clientId) is { } id) AlunoAberto = id;
    }

    /// Abre o perfil por qualquer nome que a pessoa já usou na aula; nome desconhecido não faz nada.
    public void AbrirPerfilPorNome(string nome)
    {
        if (Ledger.PessoaIdPorNome(nome) is { } id) AlunoAberto = id;
    }

    /// Uma linha por pessoa, não por conexão.
    public List<LinhaDoAluno> LinhasDosAlunos => Agrupamento.AgruparPorPessoa(
        ClientManager.IdentifiedClients, Ledger.PessoaId, p => Ledger.ResumoDaPessoa(p)?.Nome);

    /// Abaixa a mão de todas as conexões da pessoa.
    public void LowerHand(IEnumerable<string> conexoes) { foreach (var id in conexoes) LowerHand(id); }

    /// O anfitrião atendeu e abaixa a mão; o aviso vai só para aquela conexão.
    public void LowerHand(string clientId)
    {
        if (ClientManager.Clients.FirstOrDefault(c => c.Id == clientId)?.IsHandRaised != true) return;
        ClientManager.SetHandRaised(clientId, false);
        ServerService.LowerHand(clientId);
    }

    // MARK: Avisos

    private AvisoDaChamada? avisoDaChamada;
    private readonly Queue<AvisoDaChamada> filaDeAvisos = new();

    /// O aviso em tela. Ao sumir (`null`), o próximo da fila aparece: lista de presença e enquetes do
    /// mesmo encerramento aparecem uma depois da outra.
    public AvisoDaChamada? AvisoDaChamada
    {
        get => avisoDaChamada;
        set
        {
            avisoDaChamada = value == null && filaDeAvisos.Count > 0 ? filaDeAvisos.Dequeue() : value;
            Avisar();
        }
    }

    internal void MostrarAviso(AvisoDaChamada aviso)
    {
        if (AvisoDaChamada == null) AvisoDaChamada = aviso; else filaDeAvisos.Enqueue(aviso);
    }

    /// Grava o CSV da lista de presença se alguém se identificou (uma vez por sessão). Nunca lança.
    public ResultadoDaChamada SalvarChamada(DateTime? fim = null)
    {
        if (chamadaJaSalva) return new ResultadoDaChamada.Vazia();
        var f = fim ?? DateTime.Now;
        var resultado = ChamadaWriter.Salvar(Ledger.Todos(f), f, PastaDasChamadas);
        PublicarChamada(resultado);
        return resultado;
    }

    private List<AttendanceSummary>? FotografiaDaChamada(DateTime fim) =>
        (IsSessionOpen || IsStreaming) && !chamadaJaSalva ? Ledger.Todos(fim) : null;

    private async Task GravarChamada(List<AttendanceSummary>? resumos, DateTime fim)
    {
        if (resumos == null) return;
        var pasta = PastaDasChamadas;
        var resultado = await Task.Run(() => ChamadaWriter.Salvar(resumos, fim, pasta));
        PublicarChamada(resultado);
    }

    private void PublicarChamada(ResultadoDaChamada resultado)
    {
        switch (resultado)
        {
            case ResultadoDaChamada.Salva s:
                chamadaJaSalva = true;
                MostrarAviso(new AvisoDaChamada("Lista dos participantes salva", s.Arquivo));
                break;
            case ResultadoDaChamada.Falhou:
                MostrarAviso(new AvisoDaChamada("Não foi possível salvar a lista dos participantes. Verifique o espaço em disco.", null));
                break;
        }
    }

    internal async Task GravarEnquetes(List<Enquete> lista, DateTime fim)
    {
        if (lista.Count == 0) return;
        var pasta = PastaDasEnquetes;
        var resultado = await Task.Run(() => EnqueteWriter.Salvar(lista, fim, pasta));
        switch (resultado)
        {
            case ResultadoDasEnquetes.Salvas s: MostrarAviso(new AvisoDaChamada($"Enquetes salvas ({s.Enquetes})", s.Arquivo)); break;
            case ResultadoDasEnquetes.Falhou: MostrarAviso(new AvisoDaChamada("Não foi possível salvar as enquetes. Verifique o espaço em disco.", null)); break;
        }
    }

    // MARK: Permissão

    /// Se o aviso de permissão está de pé e ela já vale, limpa aviso e mensagem. Devolve se está liberada.
    public async Task<bool> ReverificarPermissao()
    {
        if (!NeedsScreenRecordingPermission) return true;
        var liberada = Permission.IsGranted() || await Permission.Probe();
        if (liberada) LiberarPermissao();
        return liberada;
    }

    private void LiberarPermissao()
    {
        NeedsScreenRecordingPermission = false;
        StreamErrorMessage = null;
    }

    public void AvisarFalhaAoReabrir()
    {
        NeedsScreenRecordingPermission = true;
        StreamErrorMessage = PermissaoDeTela.MensagemFalhaAoReabrir;
    }

    // MARK: Arquivos e chat

    /// Disponibiliza arquivos para a turma baixar. Pastas ficam de fora (basta compactá-las antes).
    public void ShareFiles(IEnumerable<string> caminhos)
    {
        var pulados = new List<string>();
        var novos = new List<SharedFile>(sharedFiles);
        foreach (var caminho in caminhos)
        {
            var nome = Path.GetFileName(Path.TrimEndingDirectorySeparator(caminho)).Normalize(NormalizationForm.FormC);
            long tamanho;
            try
            {
                var info = new FileInfo(caminho);
                if (!info.Exists) { pulados.Add(nome); continue; }
                using (File.OpenRead(caminho)) { }
                tamanho = info.Length;
            }
            catch { pulados.Add(nome); continue; }
            var completo = Path.GetFullPath(caminho);
            // O mesmo arquivo escolhido de novo não vira uma segunda linha.
            if (novos.Any(f => string.Equals(Path.GetFullPath(f.Path), completo, OperatingSystem.IsWindows()
                    ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))) continue;
            novos.Add(new SharedFile(nome, caminho, tamanho));
        }
        SharedFilesNotice = pulados.Count == 0 ? null
            : $"Não foi possível compartilhar: {string.Join(", ", pulados)}. Pastas precisam ser compactadas antes.";
        if (novos.Count == sharedFiles.Count) return;
        sharedFiles = novos;
        Avisar(nameof(SharedFiles));
        ServerService.UpdateSharedFiles(novos);
    }

    /// Tira o arquivo da lista: some da página da turma e o link para de funcionar.
    public void RemoveSharedFile(string id)
    {
        sharedFiles = sharedFiles.Where(f => f.Id != id).ToList();
        fileDownloadStats.Remove(id);
        Avisar(nameof(SharedFiles));
        Avisar(nameof(FileDownloadStatsPorArquivo));
        ServerService.UpdateSharedFiles(sharedFiles);
    }

    public void SendProfMessage(string text)
    {
        ChatManager.SendProfMessage(text);
        if (ChatManager.Messages.LastOrDefault() is { IsProf: true } ultima) ServerService.BroadcastChatMessage(ultima);
    }

    /// Fixa uma mensagem do anfitrião no topo do chat da turma. Fixar outra substitui.
    public void PinMessage(ChatMessage message)
    {
        if (!ChatManager.Pin(message)) return;
        ServerService.UpdatePinnedMessage(message.Text);
    }

    public void UnpinMessage()
    {
        if (!ChatManager.Unpin()) return;
        ServerService.UpdatePinnedMessage(null);
    }

    // MARK: Transmissão

    public async Task StartStream()
    {
        if (IsStarting || IsStreaming || IsStopping) return;
        IsStarting = true;
        try
        {
            StreamErrorMessage = null;
            var liberada = Permission.IsGranted() || await Permission.Probe();
            if (!liberada)
            {
                NeedsScreenRecordingPermission = true;
                if (jaPediuPermissao) StreamErrorMessage = "Já autorizou? Reabra o app para aplicar.";
                else
                {
                    jaPediuPermissao = true;
                    Permission.Request();
                    StreamErrorMessage = PermissaoDeTela.MensagemNegada;
                }
                return;
            }
            LiberarPermissao();

            // Antes da captura: a sessão do codificador nasce com o fps de agora.
            h264EncoderService.FramesPerSecond = CaptureService.FrameRate;
            await CaptureService.StartCapture();

            // Captura que não subiu não vira "ao vivo" com imagem vazia.
            if (!CaptureService.IsRecording)
            {
                if (CaptureService.ErrorMessage == PermissaoDeTela.MensagemNegada) NeedsScreenRecordingPermission = true;
                StreamErrorMessage = CaptureService.ErrorMessage
                    ?? "Não foi possível iniciar a captura da tela. Escolha a tela de novo e tente outra vez.";
                return;
            }

            // Sessão nova de verdade, e não a retomada depois de a captura cair sozinha.
            var ehSessaoNova = !IsSessionOpen;
            AbrirSala();
            if (!IsRoomOpen)
            {
                await CaptureService.StopCapture();
                return;
            }

            // Zera os tempos ANTES de fechar o arquivo da espera; enquete aberta na espera continua (ADR-011).
            EncerrarJogoDaTransmissao();
            Ledger.Reset(preservando: PrepararEnquetesParaNovaTransmissao());
            PrepararMetricasDaSessao();
            ServerService.ReabrirSessaoDeMetricas();
            SystemActivity.BeginTransmission("Transmitindo a tela para os participantes na rede local");
            IsStreaming = true;
            IsSessionOpen = true;
            if (ehSessaoNova) ClientManager.ReiniciarHistoricoMantendoConectados();
            IsPaused = false;
            pausadoPorqueAJanelaSumiu = false;
            chamadaJaSalva = false;
            Ledger.SetAccruing(true);
            StreamState.Reset();
            StreamStartedAt = DateTime.Now;
            UpdateServerURL();
            // Quem já estava conectado (sala de espera, ou depois de a captura cair) fica sabendo.
            ServerService.BroadcastControlMessage("STREAM_STARTED");
        }
        finally { IsStarting = false; }
    }

    /// Abre a sala de espera: servidor, anúncio e nome `.local`. Idempotente; falha vira recado.
    public void AbrirSala()
    {
        if (IsRoomOpen) return;
        try
        {
            PrepararMetricasDaSessao();
            ServerService.Start();
        }
        catch
        {
            var recado = $"Outro aplicativo está usando a conexão necessária (porta {ServerService.Port}). Feche-o: o AulaCast tenta de novo sozinho";
            recadoDaSala = recado;
            StreamErrorMessage = recado;
            AgendarReaberturaDaSala();
            return;
        }
        UpdateServerURL();   // a porta pode ter mudado (80 ou, ocupada, 8080)
        reaberturaDaSala?.Cancel();
        reaberturaDaSala = null;
        if (recadoDaSala != null && StreamErrorMessage == recadoDaSala) StreamErrorMessage = null;
        recadoDaSala = null;
        PublicarEnqueteNoServidor();
        AplicarRecebimentoNoServidor();
        AdvertiserService.StartAdvertising();
        var ip = ServerService.LocalIPAddress;
        mdnsService.Start(ip);
        ipDoNome = ip;
        IsRoomOpen = true;
        UpdateServerURL();
    }

    /// Tenta abrir a sala de novo, com espera crescente, enquanto não há transmissão. Termina quando ela
    /// abre; `FecharSala()` de propósito cancela.
    private void AgendarReaberturaDaSala()
    {
        if (reaberturaDaSala != null || IsRoomOpen) return;
        var cts = new CancellationTokenSource();
        reaberturaDaSala = cts;
        _ = Reabrir(cts.Token);

        async Task Reabrir(CancellationToken ct)
        {
            var tentativa = 0;
            while (!ct.IsCancellationRequested)
            {
                var esperas = EsperasParaReabrirSala;
                if (esperas.Length == 0) break;
                var espera = esperas[Math.Min(tentativa, esperas.Length - 1)];
                tentativa++;
                try { await Task.Delay(TimeSpan.FromSeconds(Math.Max(0, espera)), ct); }
                catch (OperationCanceledException) { return; }
                // A tentativa corre na fila da tela; espera ela terminar para saber se abriu.
                var tentativaFeita = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                Despachante.NaTela(() =>
                {
                    if (ct.IsCancellationRequested || IsRoomOpen) { tentativaFeita.TrySetResult(true); return; }
                    if (IsStarting || IsStreaming || IsStopping) { tentativaFeita.TrySetResult(false); return; }
                    try { AbrirSala(); } finally { tentativaFeita.TrySetResult(IsRoomOpen); }
                });
                var abriu = await tentativaFeita.Task;
                if (abriu) break;
            }
            Despachante.NaTela(() => { if (reaberturaDaSala == cts) reaberturaDaSala = null; });
        }
    }

    /// Fecha a sala. `deProposito` cancela a reabertura automática; o servidor que cai sozinho passa `false`.
    public void FecharSala(bool deProposito = true)
    {
        if (deProposito) { reaberturaDaSala?.Cancel(); reaberturaDaSala = null; }
        if (!IsRoomOpen) return;
        if (deProposito) { SalvarEnquetesAoFecharSala(); ReiniciarJogoDaAula(); }
        ServerService.Stop();
        AdvertiserService.StopAdvertising();
        mdnsService.Stop();
        MdnsHostname = null;
        ipDoNome = null;
        IsRoomOpen = false;
    }

    /// O servidor caiu depois de subir: encerra tudo, mostra o motivo e tenta reabrir a sala sozinho.
    private void ServerDidFail(string mensagem)
    {
        if (!(IsRoomOpen || IsSessionOpen || IsStreaming)) return;
        // A sala fecha antes de a parada avisar a turma: sem sala, não há STREAM_ENDED (o estado `ended`
        // vazaria para a próxima sala). No Mac a parada corre numa Task, que já encontra a sala fechada.
        var parar = IsSessionOpen || IsStreaming;
        FecharSala(deProposito: false);
        if (parar) UltimaGravacao = StopStream();
        recadoDaSala = mensagem;
        StreamErrorMessage = mensagem;
        AgendarReaberturaDaSala();
    }

    /// A tela muda na hora do clique; captura, servidor e arquivos são encerrados depois.
    public async Task StopStream()
    {
        if (IsStopping) return;
        var fim = DateTime.Now;
        var resumos = FotografiaDaChamada(fim);
        var teveTransmissao = IsSessionOpen || IsStreaming;
        var enquetesParaSalvar = teveTransmissao ? EncerrarEnquetesDaTransmissao() : new List<Enquete>();

        IsStopping = true;
        Ledger.SetAccruing(false);
        IsStreaming = false;
        IsPaused = false;
        ReligarJogoDaSalaDeEspera();
        pausadoPorqueAJanelaSumiu = false;
        LatestPreviewImage = null;

        await CaptureService.StopCapture();
        // Antes de soltar o vídeo: um quadro-chave em voo gravaria um segmento de inicialização velho.
        fmp4Packager.Reset();
        // A sala continua aberta (ADR-010). Sala fechada (o servidor caiu): não há a quem avisar, e o
        // aviso gravaria o estado `ended` que a próxima sala herdaria.
        if (teveTransmissao && IsRoomOpen)
            ServerService.BroadcastControlMessage("STREAM_ENDED", new Dictionary<string, string> { ["reason"] = "" });
        ServerService.EncerrarTransmissao();
        h264EncoderService.ForceNextKeyFrame();
        SystemActivity.EndTransmission();
        IsSessionOpen = false;
        StreamState.Reset();
        StreamStartedAt = null;
        IsStopping = false;

        await GravarChamada(resumos, fim);
        await GravarEnquetes(enquetesParaSalvar, fim);
    }

    /// Congela a imagem para a turma sem encerrar a transmissão.
    public void TogglePause()
    {
        pausadoPorqueAJanelaSumiu = false;   // o anfitrião assumiu: a pausa é dele
        AlternarPausa("professor");
    }

    private void AlternarPausa(string origem)
    {
        IsPaused = !IsPaused;
        ServerService.RegistrarEventoDeSessao(IsPaused ? "pausa" : "retomada", new() { ["origem"] = origem });
        StreamState.SetPaused(IsPaused);
        Ledger.SetAccruing(!IsPaused);
        // Ao retomar, o primeiro quadro tem de ser quadro-chave: a tela pode ser outra.
        if (!IsPaused) h264EncoderService.ForceNextKeyFrame();
        ServerService.BroadcastControlMessage(IsPaused ? "STREAM_PAUSED" : "STREAM_RESUMED");
        // Voltou da pausa: o jogo que o anfitrião ligou na pausa acaba.
        if (!IsPaused && Jogo.Habilitado) EncerrarJogoDaTransmissao();
    }

    /// Relê o IP e, com a sala aberta, refaz o nome `.local` quando ele mudou (troca de rede).
    /// O app chama isto quando a rede muda.
    public void UpdateServerURL()
    {
        var ip = ServerService.LocalIPAddress;
        var mudou = IsRoomOpen && ipDoNome is { } registrado && registrado != ip;
        if (mudou) ServerService.RegistrarEventoDeSessao("rede", new() { ["de"] = ipDoNome, ["para"] = ip });
        ServerURLString = $"http://{ip}{SufixoDaPorta}";
        if (mudou)
        {
            MdnsHostname = null;
            mdnsService.Stop();
            mdnsService.Start(ip);
            ipDoNome = ip;
        }
        Avisar(nameof(DisplayAddress));
    }

    // MARK: Vídeo (thread da captura)

    /// Em pausa nenhum codificador recebe quadro: o H.264 usaria imagens que a turma nunca viu como referência.
    public void DidReceiveFrame(QuadroDeTela quadro)
    {
        if (StreamState.IsPaused) return;
        h264EncoderService.Encode(quadro);   // o H.264 primeiro: o JPEG não soma ao atraso dele
        EncoderService.Encode(quadro);
    }

    public void DidReceiveEncodedFrame(byte[] data, bool isKeyFrame)
    {
        if (StreamState.IsPaused) return;
        ServerService.BroadcastFrame(data);
        if (!StreamState.ShouldUpdatePreview()) return;
        Despachante.NaTela(() => LatestPreviewImage = data);
    }

    /// O segmento de inicialização passa mesmo em pausa (senão o servidor ficaria com um `avcC` velho).
    public void DidReceiveFragment(byte[] data, bool isInitSegment, bool isKeyFrame)
    {
        if (!isInitSegment && StreamState.IsPaused) return;
        ServerService.BroadcastVideoFragment(data, isInitSegment, isKeyFrame);
    }

    // MARK: Captura

    /// A captura caiu sozinha: a sessão segue aberta (servidor e proteção contra o sono incluídos) para
    /// a turma continuar conectada; quem encerra de verdade é "Parar transmissão".
    public void CaptureDidStopUnexpectedly(string reason) => Despachante.NaTela(() =>
    {
        if (!IsStreaming) return;
        // Só a categoria: o texto pode citar o título de uma janela, que não vai para o arquivo.
        ServerService.RegistrarEventoDeSessao("captura", new() { ["motivo"] = reason.StartsWith("A janela") ? "janela fechada" : "erro do sistema" });
        StreamErrorMessage = reason;
        ServerService.BroadcastControlMessage("STREAM_ENDED", new Dictionary<string, string> { ["reason"] = reason });
        var fim = DateTime.Now;
        var resumos = FotografiaDaChamada(fim);
        Ledger.SetAccruing(false);
        IsStreaming = false;
        IsPaused = false;
        ReligarJogoDaSalaDeEspera();
        pausadoPorqueAJanelaSumiu = false;
        StreamState.Reset();
        StreamStartedAt = null;
        LatestPreviewImage = null;
        var enquetesParaSalvar = EncerrarEnquetesDaTransmissao();
        UltimaGravacao = GravarDepoisDaQueda(resumos, enquetesParaSalvar, fim);
    });

    /// A gravação em curso depois de uma queda da captura (os testes esperam por ela).
    public Task UltimaGravacao { get; private set; } = Task.CompletedTask;

    private async Task GravarDepoisDaQueda(List<AttendanceSummary>? resumos, List<Enquete> enquetes, DateTime fim)
    {
        await GravarChamada(resumos, fim);
        await GravarEnquetes(enquetes, fim);
    }

    public void CaptureDidReportError(string message) => Despachante.NaTela(() => StreamErrorMessage = message);

    /// Pausa em vez de mostrar a última imagem congelada; não troca para o monitor inteiro sozinho.
    public void CaptureSourceDidDisappear(string sourceName) => Despachante.NaTela(() =>
    {
        if (!IsStreaming) return;
        StreamErrorMessage = $"A janela “{sourceName}” foi fechada ou minimizada, e a transmissão "
            + "foi pausada. Reabra a janela ou escolha outra fonte para continuar.";
        if (!IsPaused)
        {
            AlternarPausa("janela");
            pausadoPorqueAJanelaSumiu = true;
        }
    });

    public void CaptureSourceIsAvailableAgain() => Despachante.NaTela(() =>
    {
        if (!pausadoPorqueAJanelaSumiu) return;
        pausadoPorqueAJanelaSumiu = false;
        if (IsPaused) AlternarPausa("janela");
        StreamErrorMessage = null;
    });

    // MARK: Eventos do servidor

    public void DidReceiveChatMessage(ChatMessage message) => Despachante.NaTela(() =>
    {
        ChatManager.AddMessage(message);
        if (!message.IsProf) StudentMessagesReceived++;
    });

    public void DidToggleHandRaise(string clientId, string displayName, bool isRaised) =>
        Despachante.NaTela(() => ClientManager.SetHandRaised(clientId, isRaised));

    public void DidIdentifyStudent(string clientId, string name) => Despachante.NaTela(() =>
    {
        ClientManager.Identify(clientId, name);
        Ledger.Identified(clientId, name);
        Enquetes.ConsolidarVotos();
        EnviarEstadoDaEnquete(clientId);
        EnviarEstadoDoJogoAoIdentificar(clientId);
        Avisar(nameof(LinhasDosAlunos));
    });

    public void DidChangeWatching(string clientId, bool isWatching) => Despachante.NaTela(() =>
    {
        ClientManager.SetWatching(clientId, isWatching);
        Ledger.Visibility(clientId, isWatching);
    });

    public void DidReceiveEnvironment(string clientId, string userAgent) =>
        Despachante.NaTela(() => Ledger.Environment(clientId, userAgent));

    public void DidClientConnect(ConnectedClient client) => Despachante.NaTela(() =>
    {
        ClientManager.AddOrUpdateClient(client);
        Ledger.Connected(client.Id, client.IpAddress, client.IsWatching);
    });

    public void DidClientDisconnect(string clientId) => Despachante.NaTela(() =>
    {
        var pessoa = Ledger.PessoaId(clientId);
        ClientManager.RemoveClient(clientId);
        Ledger.Disconnected(clientId);
        JogoConexaoCaiu(pessoa);
    });

    public void DidReceivePollVote(string clientId, string pollId, IReadOnlyList<string> options) =>
        Despachante.NaTela(() => ReceberVoto(clientId, pollId, options));

    public void DidReceiveGameMessage(string clientId, string type, int? amount, string? action) =>
        Despachante.NaTela(() => ReceberJogada(clientId, type, amount, action));

    // MARK: Arquivo de métricas da sessão

    private ConfiguracaoDeMetricas ConfiguracaoAtual() => new(
        CaptureService.Resolution.Rotulo(), CaptureService.FrameRate,
        CaptureService.SelectedSource?.Type == CaptureSourceType.Window ? "janela" : "monitor",
        CaptureService.AppsOcultos.Count);

    private ConfigDeCaptura ConfigDeCaptura()
    {
        var r = CaptureService.Resolution;
        var fps = CaptureService.FrameRate;
        return new ConfigDeCaptura(r.Rotulo(), fps, ParametrosDoCodificador.TaxaMediaBps(r.Width(), r.Height(), fps),
            CaptureService.SelectedSource?.Type == CaptureSourceType.Window ? "janela" : "monitor");
    }

    /// Antes de subir o servidor: o que o `inicio` traz da captura (sem títulos de janela) e de onde o
    /// `fim` tira os tempos por participante.
    private void PrepararMetricasDaSessao()
    {
        var r = CaptureService.Resolution;
        var fps = CaptureService.FrameRate;
        var alvo = ParametrosDoCodificador.TaxaMediaBps(r.Width(), r.Height(), fps);
        configAnterior = ConfiguracaoAtual();
        caixaDeConfiguracao.Definir(ConfigDeCaptura());
        var ledger = Ledger;
        var caixa = caixaDeConfiguracao;
        var encoder = h264EncoderService;
        ServerService.ConfigurarSessaoDeMetricas(new()
        {
            ["resolucao"] = r.Rotulo(), ["fps"] = fps, ["taxaAlvoMbps"] = alvo / 1_000_000.0,
            ["fonte"] = configAnterior.Fonte, ["appsOcultos"] = configAnterior.Ocultos,
        }, () => ledger.TemposPorNome(), () =>
        {
            var c = caixa.Ler();
            return encoder.Aplicado is { } a ? c with { TaxaAlvoBps = a.TaxaBps, FpsEncoder = a.Fps } : c;
        });
    }

    private void RegistrarMudancaDeConfiguracao()
    {
        caixaDeConfiguracao.Definir(ConfigDeCaptura());
        h264EncoderService.FramesPerSecond = CaptureService.FrameRate;
        var agora = ConfiguracaoAtual();
        var antes = configAnterior;
        configAnterior = agora;
        if (!IsSessionOpen || agora == antes) return;
        if (agora.Resolucao != antes.Resolucao || agora.Fps != antes.Fps || agora.Fonte != antes.Fonte)
        {
            var dados = new Dictionary<string, object?>();
            if (agora.Resolucao != antes.Resolucao) { dados["resolucaoDe"] = antes.Resolucao; dados["resolucaoPara"] = agora.Resolucao; }
            if (agora.Fps != antes.Fps) { dados["fpsDe"] = antes.Fps; dados["fpsPara"] = agora.Fps; }
            if (agora.Fonte != antes.Fonte) { dados["fonteDe"] = antes.Fonte; dados["fontePara"] = agora.Fonte; }
            var aplicado = h264EncoderService.Aplicado;
            var escolhida = ConfigDeCaptura();
            dados["taxaAlvoBpsAplicada"] = aplicado?.TaxaBps;
            dados["encoderAtualizado"] = aplicado is { } a && a.Fps == escolhida.FpsAlvo && a.TaxaBps == escolhida.TaxaAlvoBps;
            ServerService.RegistrarEventoDeSessao("config", dados);
        }
        if (agora.Ocultos != antes.Ocultos) ServerService.RegistrarEventoDeSessao("apps", new() { ["ocultos"] = agora.Ocultos });
    }

    private void RegistrarEventoDoChat() => ServerService.RegistrarEventoDeSessao("chat",
        new() { ["ligado"] = isChatEnabled, ["alunosVeemUnsAosOutros"] = isStudentChatVisibleToClass });

    /// `confirmado` com nome novo, `perdido` com `null`; nome diferente sem ter sido perdido é conflito.
    private void RegistrarEventoDoMDNS(string? nome)
    {
        var estado = nome == null ? "perdido" : MdnsHostname is { } anterior && anterior != nome ? "conflito" : "confirmado";
        ServerService.RegistrarEventoDeSessao("mdns", new() { ["estado"] = estado, ["nome"] = nome ?? "" });
    }

    private sealed class AtividadeNula : IAtividadeDoSistema
    {
        private bool segurando;
        public void BeginTransmission(string reason) => segurando = true;
        public void EndTransmission() => segurando = false;
        public bool IsHoldingActivity => segurando;
    }

    private sealed class NomeNulo : INomeNaRede
    {
        public Action<string?>? OnHostnameChange { get; set; }
        public void Start(string ip) { }
        public void Stop() { }
    }
}
