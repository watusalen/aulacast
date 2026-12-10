using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace AulaCast.Core;

/// Handshake RFC 6455 e mensagens WebSocket com os participantes (`WebSocketHandlerService`).
/// Sem transporte próprio: fala com cada navegador por uma `IConexao`.
public sealed class WebSocketHandlerService : IDisposable
{
    public IChatObserver? ChatObserver { get; set; }
    public IClientObserver? ClientObserver { get; set; }
    public IStudentPresenceObserver? PresenceObserver { get; set; }
    public IHandRaiseObserver? HandRaiseObserver { get; set; }
    public IPollObserver? PollObserver { get; set; }
    public IGameObserver? GameObserver { get; set; }

    /// Pedido de envio de arquivo (`UPLOAD_REQUEST`): (clientId, nome do participante, arquivo, bytes) → bilhete ou recusa.
    public Func<string, string, string, long, Resultado<string, RecusaDeEnvio>>? AoPedirEnvio { get; set; }
    /// Fatos do servidor para o `DEBUG_INFO` (só com o console de métricas).
    public Func<Dictionary<string, object?>>? InfoDeDepuracao { get; set; }
    /// Eventos de participante para o arquivo da sessão (entrada, saida, visibilidade, EVENT do navegador).
    public Action<string, Dictionary<string, object?>>? OnEvento { get; set; }

    /// Relógio e agendador injetáveis (os testes avançam o tempo sem esperar).
    public Func<DateTime> Agora { get; set; } = () => DateTime.Now;
    public Action<double, Action> Agendar { get; set; } = (s, a) => _ = Task.Delay(TimeSpan.FromSeconds(s)).ContinueWith(_ => a(), TaskScheduler.Default);

    private readonly object trava = new();
    private bool chatLiberado = true;
    private bool chatVisivelParaTurma;
    private Dictionary<string, object?> recebimento = new() { ["enabled"] = false, ["maxBytes"] = (int)UploadReceiverService.LimitePadrao };

    public bool IsChatEnabled
    {
        get { lock (trava) return chatLiberado; }
        set { lock (trava) chatLiberado = value; }
    }

    /// Desligado: a mensagem do participante vai só ao anfitrião e volta a quem escreveu.
    public bool IsStudentChatVisibleToClass
    {
        get { lock (trava) return chatVisivelParaTurma; }
        set { lock (trava) chatVisivelParaTurma = value; }
    }

    private readonly Dictionary<IConexao, IConexao> activeConnections = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<IConexao, WebSocketFrameDecoder> decoders = new(ReferenceEqualityComparer.Instance);
    /// Nome validado de cada participante, pelo id da conexão: o remetente do chat sai daqui.
    private readonly Dictionary<string, string> nomes = new();
    /// Console de métricas (METRICS_TABLE, DEBUG_INFO, `debugConsole`): só em build de depuração.
    public bool ConsoleDeMetricas { get; set; } = MetricasDebug.ConsoleAtivo;

    private Dictionary<string, string> estadoDaTransmissao = new() { ["stream"] = "idle" };
    private List<Dictionary<string, object?>> arquivos = new();
    private string? mensagemFixada;
    private List<Dictionary<string, object?>> enquetes = new();
    private Dictionary<string, List<DateTime>> votosRecentes = new();
    public static readonly (int Quantidade, double Janela) LimiteDeVotos = (10, 10);
    public const int MaxOpcoesNoVoto = 6;
    public const int MaxTamanhoDeId = 64;
    public static readonly (int Quantidade, double Janela) LimiteDeJogadas = (30, 10);
    private Dictionary<string, List<DateTime>> jogadasRecentes = new();

    public StudentMetricsBook Metricas { get; }

    private sealed class InfoDaConexao
    {
        public required string Ip;
        public required DateTime Desde;
        public string? UserAgent;
    }
    private readonly Dictionary<string, InfoDaConexao> infoDaConexao = new();
    private readonly HashSet<string> entradaPendente = new();
    public const double EsperaDoAmbiente = 0.75;

    private readonly Dictionary<IConexao, DateTime> ultimaAtividade = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<IConexao, string> alunoDaConexao = new(ReferenceEqualityComparer.Instance);
    private readonly Timer? vigia;

    /// O navegador manda PING a cada 10 s; três batidas perdidas são conexão morta.
    public const double TempoMaximoOcioso = 30;
    private const int MaxPayloadBytes = 1 << 20;
    public const int MaxNameLength = 40;
    public const int MaxChatLength = 1000;

    public WebSocketHandlerService(StudentMetricsBook? metricas = null, bool vigiarOciosas = true)
    {
        Metricas = metricas ?? new StudentMetricsBook();
        if (vigiarOciosas) vigia = new Timer(_ => DerrubarOciosas(), null, TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(10));
    }

    public void Dispose() => vigia?.Dispose();

    /// Encerra as conexões sem sinal há `TempoMaximoOcioso` (notebook que dormiu não manda FIN).
    public void DerrubarOciosas()
    {
        var limite = Agora().AddSeconds(-TempoMaximoOcioso);
        List<(IConexao, string)> mortas;
        lock (trava)
        {
            mortas = ultimaAtividade.Where(i => i.Value < limite)
                .Where(i => activeConnections.ContainsKey(i.Key) && alunoDaConexao.ContainsKey(i.Key))
                .Select(i => (i.Key, alunoDaConexao[i.Key])).ToList();
        }
        foreach (var (conexao, aluno) in mortas)
        {
            RemoveConnection(conexao, aluno, $"sem sinal por {(int)TempoMaximoOcioso} s");
            conexao.Cancelar();
        }
    }

    // MARK: Handshake

    /// Responde 101 (ou 400 sem `Sec-WebSocket-Key`), registra a conexão, manda o CONNECTED e começa a escutar.
    public bool HandleHandshake(IConexao conexao, string request)
    {
        var clientKey = ExtractHeader("Sec-WebSocket-Key", request);
        if (string.IsNullOrEmpty(clientKey))
        {
            conexao.Enviar(Encoding.UTF8.GetBytes("HTTP/1.1 400 Bad Request\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"));
            conexao.Encerrar();
            return false;
        }

        var resposta = "HTTP/1.1 101 Switching Protocols\r\n" +
                       "Upgrade: websocket\r\n" +
                       "Connection: Upgrade\r\n" +
                       $"Sec-WebSocket-Accept: {CalculateAcceptKey(clientKey)}\r\n\r\n";
        conexao.Enviar(Encoding.UTF8.GetBytes(resposta));

        lock (trava)
        {
            activeConnections[conexao] = conexao;
            ultimaAtividade[conexao] = Agora();
        }

        var clientIp = conexao.Ip;
        var cliente = new ConnectedClient($"Aluno-{Texto.Sufixo(clientIp, 4)}", clientIp);
        var ua = ExtractHeader("User-Agent", request);
        if (ua is not null) ua = Texto.Prefixo(ua, 200);
        lock (trava)
        {
            alunoDaConexao[conexao] = cliente.Id;
            var ipLimpo = clientIp.Split('%')[0];
            infoDaConexao[cliente.Id] = new InfoDaConexao { Ip = ipLimpo, Desde = Agora(), UserAgent = ua };
        }
        ClientObserver?.DidClientConnect(cliente);

        Dictionary<string, object?> boasVindas;
        lock (trava) boasVindas = PayloadDeBoasVindas();
        conexao.Enviar(WebSocketFrameEncoder.TextFrame(Serializar(new Dictionary<string, object?> { ["type"] = "CONNECTED", ["payload"] = boasVindas })));
        if (ConsoleDeMetricas && InfoDeDepuracao?.Invoke() is { } info)
            conexao.Enviar(WebSocketFrameEncoder.TextFrame(Serializar(new Dictionary<string, object?> { ["type"] = "DEBUG_INFO", ["payload"] = info })));

        _ = Task.Run(() => ListenForFrames(conexao, cliente.Id, cliente.Name));
        return true;
    }

    // MARK: Mensagens para a turma

    private static string ChatMessageJSON(ChatMessage m) => Serializar(new Dictionary<string, object?>
    {
        ["type"] = "CHAT_MESSAGE",
        ["payload"] = new Dictionary<string, object?> { ["sender"] = m.Sender, ["text"] = m.Text, ["isProf"] = m.IsProf },
    });

    private List<IConexao> Conexoes()
    {
        lock (trava) return activeConnections.Keys.ToList();
    }

    private void ParaTodos(string json)
    {
        var frame = WebSocketFrameEncoder.TextFrame(json);
        foreach (var c in Conexoes()) c.Enviar(frame);
    }

    public void BroadcastChatMessage(ChatMessage message) => ParaTodos(ChatMessageJSON(message));

    private static void SendChatMessage(ChatMessage message, IConexao conexao) =>
        SendTextFrame(conexao, ChatMessageJSON(message));

    /// Mensagem de controle para todos. Sem payload, a chave `payload` não vai.
    public void BroadcastControlMessage(string type, IReadOnlyDictionary<string, string>? payload = null)
    {
        RegistrarEstado(type, payload);
        var msg = new Dictionary<string, object?> { ["type"] = type };
        if (payload is not null) msg["payload"] = payload.ToDictionary(p => p.Key, p => (object?)p.Value);
        ParaTodos(Serializar(msg));
    }

    private void RegistrarEstado(string type, IReadOnlyDictionary<string, string>? payload)
    {
        Dictionary<string, string> novo;
        switch (type)
        {
            case "STREAM_STARTED" or "STREAM_RESUMED": novo = new() { ["stream"] = "live" }; break;
            case "STREAM_PAUSED": novo = new() { ["stream"] = "paused" }; break;
            case "STREAM_ENDED": novo = new() { ["stream"] = "ended", ["reason"] = payload?.GetValueOrDefault("reason") ?? "" }; break;
            default: return;
        }
        lock (trava) estadoDaTransmissao = novo;
    }

    /// Guarda a lista de arquivos e manda a lista nova a toda a turma.
    public void AnunciarArquivos(IEnumerable<SharedFile> lista)
    {
        var itens = lista.Select(f => new Dictionary<string, object?> { ["id"] = f.Id, ["name"] = f.Name, ["size"] = f.Size }).ToList();
        lock (trava) arquivos = itens;
        ParaTodos(Serializar(new Dictionary<string, object?> { ["type"] = "FILES", ["payload"] = new Dictionary<string, object?> { ["files"] = itens } }));
    }

    /// Fixa (ou, com `null`, desafixa) a mensagem do topo do chat e avisa toda a turma.
    public void FixarMensagem(string? texto)
    {
        lock (trava) mensagemFixada = texto;
        ParaTodos(Serializar(new Dictionary<string, object?>
        {
            ["type"] = "CHAT_PINNED",
            ["payload"] = new Dictionary<string, object?> { ["text"] = texto },
        }));
    }

    public void AnunciarEnquete(Dictionary<string, object?>? snapshot) =>
        AnunciarEnquetes(snapshot is null ? new() : new() { snapshot });

    /// Guarda os retratos das enquetes para o CONNECTED (lista vazia limpa).
    public void AnunciarEnquetes(List<Dictionary<string, object?>> snapshots)
    {
        lock (trava) enquetes = snapshots;
    }

    /// Manda a mensagem a todas as conexões ou só às do `clientId`. Quem ainda não se identificou
    /// também recebe a abertura (só vê a pergunta).
    public void EnviarEnquete(string type, Dictionary<string, object?> payload, string? clientId)
    {
        List<IConexao> conexoes;
        lock (trava)
            conexoes = activeConnections.Keys.Where(c => clientId is null || alunoDaConexao.GetValueOrDefault(c) == clientId).ToList();
        if (conexoes.Count == 0) return;
        var frame = WebSocketFrameEncoder.TextFrame(Serializar(new Dictionary<string, object?> { ["type"] = type, ["payload"] = payload }));
        foreach (var c in conexoes) c.Enviar(frame);
    }

    /// Conta o voto na janela do IP da conexão (sem IP conhecido, do próprio `clientId`).
    public bool PermitirVoto(string clientId, DateTime? agora = null)
    {
        string ip;
        lock (trava) ip = infoDaConexao.GetValueOrDefault(clientId)?.Ip ?? clientId;
        return PermitirVotoPorIp(ip, agora ?? Agora());
    }

    public bool PermitirVotoPorIp(string ip, DateTime agora)
    {
        lock (trava) return Permitir(ref votosRecentes, ip, agora, LimiteDeVotos);
    }

    /// Guarda o retrato do recebimento para o CONNECTED.
    public void AnunciarRecebimento(Dictionary<string, object?> retrato)
    {
        lock (trava) recebimento = retrato;
    }

    public bool PermitirJogada(string clientId, DateTime? agora = null)
    {
        lock (trava) return Permitir(ref jogadasRecentes, clientId, agora ?? Agora(), LimiteDeJogadas);
    }

    /// Janela deslizante; chaves sem uso na janela são podadas acima de 256.
    private static bool Permitir(ref Dictionary<string, List<DateTime>> mapa, string chave, DateTime agora, (int Quantidade, double Janela) limite)
    {
        bool Recente(DateTime d) => (agora - d).TotalSeconds < limite.Janela;
        if (mapa.Count > 256)
            mapa = mapa.Where(p => p.Value.Any(Recente)).ToDictionary(p => p.Key, p => p.Value);
        var recentes = (mapa.GetValueOrDefault(chave) ?? new()).Where(Recente).ToList();
        if (recentes.Count >= limite.Quantidade) { mapa[chave] = recentes; return false; }
        recentes.Add(agora);
        mapa[chave] = recentes;
        return true;
    }

    /// O anfitrião abaixou a mão do participante: avisa só a conexão dele.
    public void AbaixarMao(string clientId)
    {
        IConexao? conexao;
        lock (trava) conexao = alunoDaConexao.FirstOrDefault(p => p.Value == clientId).Key;
        if (conexao is null) return;
        lock (trava) if (!activeConnections.ContainsKey(conexao)) return;
        SendTextFrame(conexao, "{\"type\":\"HAND_LOWERED\"}");
    }

    public static string Serializar(Dictionary<string, object?> mensagem) => Json.Texto(mensagem);

    /// Payload do CONNECTED. Chamar com a trava tomada. `metricas` vale em todo build; `debugConsole`
    /// só com o console de métricas (ADR-006). Os dois vão como texto "true", como no Mac.
    public Dictionary<string, object?> PayloadDeBoasVindas()
    {
        var b = estadoDaTransmissao.ToDictionary(p => p.Key, p => (object?)p.Value);
        b["chatEnabled"] = chatLiberado;
        b["chatVisibleToClass"] = chatVisivelParaTurma;
        b["files"] = arquivos;
        b["metricas"] = "true";
        if (ConsoleDeMetricas) b["debugConsole"] = "true";
        if (mensagemFixada is not null) b["pinned"] = mensagemFixada;
        if (enquetes.Count > 0) { b["poll"] = enquetes[0]; b["polls"] = enquetes; }
        b["upload"] = recebimento;
        return b;
    }

    /// Volta ao estado de uma sessão nova (servidor parado e religado).
    public void Reset()
    {
        lock (trava)
        {
            estadoDaTransmissao = new() { ["stream"] = "idle" };
            enquetes = new();
            votosRecentes.Clear();
            jogadasRecentes.Clear();
            infoDaConexao.Clear();
            entradaPendente.Clear();
        }
        Metricas.RemoverTudo();
    }

    /// Manda `METRICS_TABLE` à turma e devolve as linhas (para o log). Só com o console de métricas.
    public List<Dictionary<string, object?>> BroadcastMetricsTable(Dictionary<string, object?> resumo)
    {
        List<IConexao> conexoes;
        Dictionary<string, string> copia;
        lock (trava) { conexoes = activeConnections.Keys.ToList(); copia = new(nomes); }
        var linhas = Metricas.Linhas(copia);
        if (!ConsoleDeMetricas) return linhas;
        var comVideo = resumo.GetValueOrDefault("alunos") is int n ? n : 0;
        if (conexoes.Count == 0 || (linhas.Count == 0 && comVideo == 0)) return linhas;
        var payload = new Dictionary<string, object?>(resumo) { ["rows"] = linhas };
        var frame = WebSocketFrameEncoder.TextFrame(Serializar(new Dictionary<string, object?> { ["type"] = "METRICS_TABLE", ["payload"] = payload }));
        foreach (var c in conexoes) c.Enviar(frame);
        return linhas;
    }

    // MARK: Arquivo da sessão

    private void AgendarEntrada(string clientId)
    {
        lock (trava) entradaPendente.Add(clientId);
        Agendar(EsperaDoAmbiente, () => EmitirEntrada(clientId));
    }

    /// Escreve a linha `entrada` uma única vez: quando o `ENV` chega, ao fim da espera ou antes da `saida`.
    private void EmitirEntrada(string clientId)
    {
        string? nome;
        InfoDaConexao? info;
        lock (trava)
        {
            if (!entradaPendente.Remove(clientId) || !nomes.TryGetValue(clientId, out nome)) return;
            info = infoDaConexao.GetValueOrDefault(clientId);
        }
        var amb = Metricas.Ambiente(clientId);
        OnEvento?.Invoke("entrada", new Dictionary<string, object?>
        {
            ["nome"] = nome,
            ["ip"] = info?.Ip,
            ["userAgent"] = info?.UserAgent,
            ["plataforma"] = amb?.Plataforma,
            ["telaLarg"] = amb?.TelaLarg,
            ["telaAlt"] = amb?.TelaAlt,
            ["dpr"] = amb?.Dpr,
            ["idioma"] = amb?.Idioma,
            ["conexaoTipo"] = amb?.Conexao?.Tipo,
            ["conexaoDownlinkMbps"] = amb?.Conexao?.DownlinkMbps,
            ["conexaoRttMs"] = amb?.Conexao?.RttMs,
        });
    }

    /// Escreve já as `entrada` que ainda esperam o `ENV` (o servidor vai parar).
    public void DescarregarEntradas()
    {
        List<string> pendentes;
        lock (trava) pendentes = entradaPendente.ToList();
        foreach (var p in pendentes) EmitirEntrada(p);
    }

    /// Uma linha `aluno` por participante identificado, ordenada por nome, no máximo `MaxLinhas`.
    public List<Dictionary<string, object?>> LinhasDeAluno(IEnumerable<MedidaDeConexao> conexoes)
    {
        Dictionary<string, string> copia;
        Dictionary<string, string> ips;
        lock (trava)
        {
            copia = new(nomes);
            ips = infoDaConexao.ToDictionary(p => p.Key, p => p.Value.Ip);
        }
        var relatorios = Metricas.Relatorios(copia);
        var comIp = ips.Where(p => copia.ContainsKey(p.Key)).ToDictionary(p => p.Key, p => p.Value);
        var srv = StreamAttribution.Atribuir(comIp, conexoes);
        return copia.OrderBy(p => p.Value, StringComparer.Ordinal).Take(StudentMetricsBook.MaxLinhas).Select(p =>
        {
            var tem = relatorios.TryGetValue(p.Key, out var r);
            return MetricsFileLogger.LinhaDeAluno(p.Value, tem ? r.Relatorio : null, tem ? r.ReportadoHa : null, srv.GetValueOrDefault(p.Key));
        }).ToList();
    }

    private string? NomeValidado(string clientId)
    {
        lock (trava) return nomes.GetValueOrDefault(clientId);
    }

    private string NomeIdentificado(string clientId, string fallback)
    {
        lock (trava) return nomes.GetValueOrDefault(clientId) ?? fallback;
    }

    /// Cabeçalho HTTP sem diferenciar maiúsculas.
    public static string? ExtractHeader(string nome, string request)
    {
        foreach (var linha in request.Split("\r\n"))
        {
            int i = linha.IndexOf(':');
            if (i < 0) continue;
            if (string.Equals(linha[..i].Trim(), nome, StringComparison.OrdinalIgnoreCase)) return linha[(i + 1)..].Trim();
        }
        return null;
    }

    // MARK: Escuta

    private async Task ListenForFrames(IConexao conexao, string clientId, string fallbackName)
    {
        var buffer = new byte[65536];
        while (true)
        {
            int lidos;
            bool erro = false;
            try { lidos = await conexao.ReceberAsync(buffer).ConfigureAwait(false); }
            catch (Exception) { lidos = 0; erro = true; }

            if (lidos > 0) ConsumeFrames(buffer.AsSpan(0, lidos), conexao, clientId, fallbackName);

            if (lidos == 0)
            {
                // Cancelar devolve o socket ao sistema (sem isso ficava em CLOSE_WAIT).
                RemoveConnection(conexao, clientId, erro ? "erro" : "fechou a aba");
                conexao.Cancelar();
                return;
            }
            // O frame acabou de encerrar a conexão (CLOSE ou malformado): não volta a escutar.
            if (!IsActive(conexao)) return;
        }
    }

    private bool IsActive(IConexao c)
    {
        lock (trava) return activeConnections.ContainsKey(c);
    }

    /// Encerra o registro da conexão e avisa o anfitrião, uma única vez.
    private void RemoveConnection(IConexao conexao, string clientId, string motivo)
    {
        EmitirEntrada(clientId);
        bool estavaAtiva;
        string? nomeQueSaiu;
        InfoDaConexao? info;
        lock (trava)
        {
            estavaAtiva = activeConnections.Remove(conexao);
            nomeQueSaiu = nomes.GetValueOrDefault(clientId);
            decoders.Remove(conexao);
            nomes.Remove(clientId);
            Metricas.Remover(clientId);
            ultimaAtividade.Remove(conexao);
            alunoDaConexao.Remove(conexao);
            infoDaConexao.Remove(clientId, out info);
            entradaPendente.Remove(clientId);
        }
        if (!estavaAtiva) return;
        if (nomeQueSaiu is not null)
        {
            var dados = new Dictionary<string, object?> { ["nome"] = nomeQueSaiu, ["motivo"] = motivo };
            if (info is not null)
            {
                dados["ip"] = info.Ip;
                dados["duracaoS"] = (int)(Agora() - info.Desde).TotalSeconds;
            }
            OnEvento?.Invoke("saida", dados);
        }
        ClientObserver?.DidClientDisconnect(clientId);
    }

    /// Acumula os bytes e consome todos os frames completos (TCP cola e parte frames).
    private void ConsumeFrames(ReadOnlySpan<byte> novos, IConexao conexao, string clientId, string fallbackName)
    {
        WebSocketFrameDecoder decoder;
        lock (trava)
        {
            if (activeConnections.ContainsKey(conexao)) ultimaAtividade[conexao] = Agora();
            if (!decoders.TryGetValue(conexao, out decoder!))
                decoders[conexao] = decoder = new WebSocketFrameDecoder(MaxPayloadBytes, exigirMascara: true);
        }
        var resultado = decoder.Consume(novos);

        bool encerrar = resultado.ViolacaoDeProtocolo;
        byte[]? respostaDeClose = null;
        foreach (var frame in resultado.Frames)
        {
            if (frame.IsClose)
            {
                encerrar = true;
                // Devolve o CLOSE com o código recebido antes de fechar (RFC 6455).
                respostaDeClose = WebSocketFrameEncoder.CloseFrame(frame.Payload.AsSpan(0, Math.Min(2, frame.Payload.Length)));
                break;
            }
            if (frame.IsPing)
                conexao.Enviar(WebSocketFrameEncoder.PongFrame(frame.Payload));
            else if (frame.IsText && TryUtf8(frame.Payload, out var json))
                ProcessClientJSON(json, clientId, fallbackName, conexao);
        }

        if (encerrar)
        {
            RemoveConnection(conexao, clientId, respostaDeClose is not null ? "fechou a aba" : "erro");
            if (respostaDeClose is not null) { conexao.Enviar(respostaDeClose); conexao.Encerrar(); }
            else conexao.Cancelar();
        }
    }

    private static bool TryUtf8(byte[] dados, out string texto)
    {
        try { texto = new UTF8Encoding(false, true).GetString(dados); return true; }
        catch (DecoderFallbackException) { texto = ""; return false; }
    }

    // MARK: Mensagens do participante

    /// Processa um comando JSON do navegador. Formato torto é ignorado sem derrubar ninguém.
    public void ProcessClientJSON(string jsonString, string clientId, string fallbackName, IConexao conexao)
    {
        JsonDocument doc;
        try { doc = JsonDocument.Parse(jsonString); }
        catch (JsonException) { return; }
        using var _ = doc;
        var raiz = doc.RootElement;
        if (raiz.ValueKind != JsonValueKind.Object || !raiz.TryGetProperty("type", out var tipoEl) || tipoEl.ValueKind != JsonValueKind.String) return;
        var type = tipoEl.GetString()!;
        JsonElement? payload = raiz.TryGetProperty("payload", out var p) && p.ValueKind == JsonValueKind.Object ? p.Clone() : null;

        switch (type)
        {
            case "RAISE_HAND":
            {
                // Só de quem passou pelo IDENTIFY; o nome é o validado, nunca um campo da mensagem.
                if (NomeValidado(clientId) is not { } nome) return;
                if (ComoBool(Campo(payload, "active")) is not { } ativa) return;
                HandRaiseObserver?.DidToggleHandRaise(clientId, nome, ativa);
                SendTextFrame(conexao, Serializar(new() { ["type"] = "RAISE_HAND_ACK", ["payload"] = new Dictionary<string, object?> { ["active"] = ativa } }));
                break;
            }
            case "CHAT_SEND":
            {
                if (!IsChatEnabled) return;
                var text = ComoTexto(Campo(payload, "text")) ?? "";
                var sender = NomeIdentificado(clientId, fallbackName);
                var aparado = Texto.Prefixo(AparaEspacos(text), MaxChatLength);
                if (aparado.Length == 0) return;
                var msg = new ChatMessage(sender, aparado, false);
                ChatObserver?.DidReceiveChatMessage(msg);
                // Visível à turma: o broadcast já inclui quem escreveu (não somar com o envio só a ele).
                if (IsStudentChatVisibleToClass) BroadcastChatMessage(msg);
                else SendChatMessage(msg, conexao);
                break;
            }
            case "POLL_VOTE":
            {
                if (NomeValidado(clientId) is null || !PermitirVoto(clientId)) return;
                var id = ComoTexto(Campo(payload, "id"));
                if (string.IsNullOrEmpty(id) || Texto.Comprimento(id) > MaxTamanhoDeId) return;
                var opcoes = ComoListaDeTextos(Campo(payload, "options"));
                if (opcoes is null || opcoes.Count == 0 || opcoes.Count > MaxOpcoesNoVoto) return;
                if (!opcoes.All(o => o.Length > 0 && Texto.Comprimento(o) <= MaxTamanhoDeId)) return;
                PollObserver?.DidReceivePollVote(clientId, id, opcoes);
                break;
            }
            case "GAME_JOIN" or "GAME_LEAVE" or "GAME_BET" or "GAME_ACTION":
            {
                if (NomeValidado(clientId) is null || !PermitirJogada(clientId)) return;
                var valor = ComoInt(Campo(payload, "amount"));
                var acao = ComoTexto(Campo(payload, "action"));
                if (valor is { } v && (v < 0 || v > 1_000_000)) return;
                if (acao is not null && acao is not ("hit" or "stand" or "double")) return;
                GameObserver?.DidReceiveGameMessage(clientId, type, valor, acao);
                break;
            }
            case "UPLOAD_REQUEST":
            {
                if (NomeValidado(clientId) is not { } nome || !PermitirJogada(clientId)) return;
                var arquivo = ComoTexto(Campo(payload, "name"));
                if (string.IsNullOrEmpty(arquivo) || Texto.Comprimento(arquivo) > 512) return;
                if (ComoInt64(Campo(payload, "size")) is not { } tamanho || tamanho < 0) return;
                var r = AoPedirEnvio?.Invoke(clientId, nome, arquivo, tamanho) ?? Resultado<string, RecusaDeEnvio>.Falha(RecusaDeEnvio.Desligado);
                Dictionary<string, object?> resposta;
                if (r.Ok) resposta = new() { ["token"] = r.Valor };
                else
                {
                    long limite;
                    lock (trava) limite = recebimento.GetValueOrDefault("maxBytes") is int m ? m : UploadReceiverService.LimitePadrao;
                    resposta = new() { ["reason"] = r.Erro.Codigo(), ["message"] = r.Erro.Mensagem(limite) };
                }
                SendTextFrame(conexao, Serializar(new() { ["type"] = r.Ok ? "UPLOAD_READY" : "UPLOAD_REJECTED", ["payload"] = resposta }));
                break;
            }
            case "IDENTIFY":
            {
                var nome = AparaEspacos(ComoTexto(Campo(payload, "name")) ?? "");
                int n = Texto.Comprimento(nome);
                // Revalida no servidor: a checagem do navegador não basta.
                if (n < 2)
                {
                    var motivo = nome.Length == 0 ? "Digite seu nome para entrar" : "Digite pelo menos 2 letras";
                    SendTextFrame(conexao, $"{{\"type\":\"IDENTIFY_REJECTED\",\"payload\":{{\"reason\":\"{motivo}\"}}}}");
                    return;
                }
                if (n > MaxNameLength)
                {
                    SendTextFrame(conexao, $"{{\"type\":\"IDENTIFY_REJECTED\",\"payload\":{{\"reason\":\"Use até {MaxNameLength} caracteres\"}}}}");
                    return;
                }
                lock (trava) nomes[clientId] = nome;
                PresenceObserver?.DidIdentifyStudent(clientId, nome);
                AgendarEntrada(clientId);
                SendTextFrame(conexao, "{\"type\":\"IDENTIFY_ACCEPTED\"}");
                break;
            }
            case "PRESENCE":
            {
                var visivel = ComoBool(Campo(payload, "visible")) ?? true;
                PresenceObserver?.DidChangeWatching(clientId, visivel);
                if (NomeValidado(clientId) is { } nome)
                    OnEvento?.Invoke("visibilidade", new() { ["nome"] = nome, ["visivel"] = visivel });
                break;
            }
            case "METRICS":
                if (NomeValidado(clientId) is null) return;
                Metricas.Registrar(clientId, payload);
                break;
            case "ENV":
            {
                if (NomeValidado(clientId) is null) return;
                if (Metricas.RegistrarAmbiente(clientId, payload) is not { } amb) return;
                if (amb.UserAgent is { } uaEnv)
                {
                    lock (trava) if (infoDaConexao.TryGetValue(clientId, out var info)) info.UserAgent = uaEnv;
                    PresenceObserver?.DidReceiveEnvironment(clientId, uaEnv);
                }
                EmitirEntrada(clientId);
                break;
            }
            case "EVENT":
            {
                if (NomeValidado(clientId) is not { } nome) return;
                if (Metricas.RegistrarEvento(clientId, payload) is not { } evento) return;
                var dados = evento.Dados.ToDictionary(d => d.Key, d => (object?)d.Value);
                dados["nome"] = nome;
                OnEvento?.Invoke(evento.Tipo, dados);
                break;
            }
            case "PING":
                SendTextFrame(conexao, "{\"type\":\"PONG\"}");
                break;
        }
    }

    public static void SendTextFrame(IConexao conexao, string texto) => conexao.Enviar(WebSocketFrameEncoder.TextFrame(texto));

    public static string CalculateAcceptKey(string clientKey) =>
        Convert.ToBase64String(SHA1.HashData(Encoding.UTF8.GetBytes(clientKey + "258EAFA5-E914-47DA-95CA-C5AB0DC85B11")));

    // MARK: Leitura do JSON como o `as?` do Swift (NSNumber 0/1 vira Bool; número inteiro vira Int)

    private static JsonElement? Campo(JsonElement? obj, string nome) =>
        obj is { } o && o.TryGetProperty(nome, out var v) ? v : null;

    private static string? ComoTexto(JsonElement? e) => e is { ValueKind: JsonValueKind.String } v ? v.GetString() : null;

    private static bool? ComoBool(JsonElement? e) => e switch
    {
        { ValueKind: JsonValueKind.True } => true,
        { ValueKind: JsonValueKind.False } => false,
        { ValueKind: JsonValueKind.Number } v when v.TryGetDouble(out var d) && (d == 0 || d == 1) => d == 1,
        _ => null,
    };

    private static int? ComoInt(JsonElement? e) => e switch
    {
        { ValueKind: JsonValueKind.True } => 1,
        { ValueKind: JsonValueKind.False } => 0,
        { ValueKind: JsonValueKind.Number } v when v.TryGetDouble(out var d) && d == Math.Floor(d) && d >= int.MinValue && d <= int.MaxValue => (int)d,
        _ => null,
    };

    private static long? ComoInt64(JsonElement? e) => e switch
    {
        { ValueKind: JsonValueKind.True } => 1,
        { ValueKind: JsonValueKind.False } => 0,
        { ValueKind: JsonValueKind.Number } v when v.TryGetDouble(out var d) && double.IsFinite(d) && Math.Abs(d) < 9.2e18 => (long)d,
        _ => null,
    };

    private static List<string>? ComoListaDeTextos(JsonElement? e)
    {
        if (e is not { ValueKind: JsonValueKind.Array } a) return null;
        var lista = new List<string>();
        foreach (var item in a.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.String) return null;
            lista.Add(item.GetString()!);
        }
        return lista;
    }

    /// `trimmingCharacters(in: .whitespacesAndNewlines)`.
    private static string AparaEspacos(string s) => s.Trim();
}
