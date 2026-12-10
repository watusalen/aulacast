using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using AulaCast.Core;
using Xunit;

namespace AulaCast.Core.Tests;

/// Conexão de mentira: guarda o que o servidor mandou e entrega o que o teste "digitou".
internal sealed class ConexaoFalsa : IConexao
{
    private readonly Channel<byte[]> entrada = Channel.CreateUnbounded<byte[]>();
    private readonly object trava = new();
    private readonly List<byte[]> enviados = new();
    public string Ip { get; init; } = "192.168.0.10";
    public bool Encerrada { get; private set; }
    public bool Cancelada { get; private set; }

    public void Enviar(byte[] dados) { lock (trava) enviados.Add(dados); }
    public Task<bool> EnviarAsync(byte[] dados) { Enviar(dados); return Task.FromResult(!Cancelada); }
    public void Encerrar() { Encerrada = true; entrada.Writer.TryComplete(); }
    public void Cancelar() { Cancelada = true; entrada.Writer.TryComplete(); }

    public async Task<int> ReceberAsync(Memory<byte> destino)
    {
        if (!await entrada.Reader.WaitToReadAsync()) return 0;
        var b = await entrada.Reader.ReadAsync();
        b.CopyTo(destino);
        return b.Length;
    }

    public void Chegar(byte[] b) => entrada.Writer.TryWrite(b);
    public void ChegarTexto(string json) => Chegar(ServidorTests.FrameMascarado(0x1, true, json));
    public void FecharDoOutroLado() => entrada.Writer.TryComplete();

    public List<byte[]> Enviados { get { lock (trava) return enviados.ToList(); } }

    /// Textos dos frames enviados (o primeiro envio é o cabeçalho HTTP).
    public List<string> Textos()
    {
        var lista = new List<string>();
        foreach (var b in Enviados.Skip(1))
        {
            var r = new WebSocketFrameDecoder(1 << 24).Consume(b);
            lista.AddRange(r.Frames.Where(f => f.IsText).Select(f => Encoding.UTF8.GetString(f.Payload)));
        }
        return lista;
    }
}

internal sealed class Coletor : IClientObserver, IStudentPresenceObserver, IChatObserver, IHandRaiseObserver, IPollObserver, IGameObserver
{
    private readonly object t = new();
    public readonly List<ConnectedClient> Conectados = new();
    public readonly List<string> Saidas = new();
    public readonly List<(string Id, string Nome)> Identificacoes = new();
    public readonly List<(string Id, bool Assistindo)> Presencas = new();
    public readonly List<ChatMessage> Chat = new();
    public readonly List<(string Id, string Nome, bool Levantada)> Maos = new();
    public readonly List<(string Id, string Enquete, IReadOnlyList<string> Opcoes)> Votos = new();
    public readonly List<(string Id, string Tipo, int? Valor, string? Acao)> Jogadas = new();
    public readonly List<string> UserAgents = new();

    public void DidClientConnect(ConnectedClient c) { lock (t) Conectados.Add(c); }
    public void DidClientDisconnect(string id) { lock (t) Saidas.Add(id); }
    public void DidIdentifyStudent(string id, string nome) { lock (t) Identificacoes.Add((id, nome)); }
    public void DidChangeWatching(string id, bool v) { lock (t) Presencas.Add((id, v)); }
    public void DidReceiveEnvironment(string id, string ua) { lock (t) UserAgents.Add(ua); }
    public void DidReceiveChatMessage(ChatMessage m) { lock (t) Chat.Add(m); }
    public void DidToggleHandRaise(string id, string nome, bool l) { lock (t) Maos.Add((id, nome, l)); }
    public void DidReceivePollVote(string id, string e, IReadOnlyList<string> o) { lock (t) Votos.Add((id, e, o)); }
    public void DidReceiveGameMessage(string id, string tipo, int? v, string? a) { lock (t) Jogadas.Add((id, tipo, v, a)); }
}

public class ServidorTests
{
    internal static byte[] FrameMascarado(byte opcode, bool fin, string texto)
    {
        var payload = Encoding.UTF8.GetBytes(texto);
        var mascara = new byte[] { 0x1A, 0x2B, 0x3C, 0x4D };
        var f = new List<byte> { (byte)((fin ? 0x80 : 0) | opcode) };
        if (payload.Length <= 125) f.Add((byte)(0x80 | payload.Length));
        else { f.Add(0x80 | 126); f.Add((byte)(payload.Length >> 8)); f.Add((byte)payload.Length); }
        f.AddRange(mascara);
        for (int i = 0; i < payload.Length; i++) f.Add((byte)(payload[i] ^ mascara[i % 4]));
        return f.ToArray();
    }

    internal static async Task Esperar(Func<bool> condicao, int ms = 3000)
    {
        var fim = DateTime.UtcNow.AddMilliseconds(ms);
        while (!condicao() && DateTime.UtcNow < fim) await Task.Delay(10);
    }

    private const string Handshake = "GET /ws HTTP/1.1\r\nHost: x\r\nUpgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Key: dGhlIHNhbXBsZSBub25jZQ==\r\nUser-Agent: Teste\r\n\r\n";

    private static (WebSocketHandlerService, Coletor) Handler()
    {
        var h = new WebSocketHandlerService(vigiarOciosas: false) { ConsoleDeMetricas = false, Agendar = (_, _) => { } };
        var c = new Coletor();
        h.ClientObserver = c; h.PresenceObserver = c; h.ChatObserver = c; h.HandRaiseObserver = c; h.PollObserver = c; h.GameObserver = c;
        return (h, c);
    }

    private static async Task<ConexaoFalsa> Entrar(WebSocketHandlerService h, string? nome = null, string ip = "192.168.0.10")
    {
        var c = new ConexaoFalsa { Ip = ip };
        Assert.True(h.HandleHandshake(c, Handshake));
        if (nome is not null)
        {
            c.ChegarTexto($"{{\"type\":\"IDENTIFY\",\"payload\":{{\"name\":\"{nome}\"}}}}");
            await Esperar(() => c.Textos().Contains("{\"type\":\"IDENTIFY_ACCEPTED\"}"));
        }
        return c;
    }

    private static JsonElement Ultima(ConexaoFalsa c, string tipo) =>
        c.Textos().Select(t => JsonDocument.Parse(t).RootElement).Last(e => e.GetProperty("type").GetString() == tipo);

    // MARK: Seção 7 e 14 — frames

    [Fact]
    public void Frames_coladosPartidosEInvalidos()
    {
        var colados = new List<byte> { 0x89, 0x80, 0, 0, 0, 0 };
        colados.AddRange(FrameMascarado(0x1, true, "{\"type\":\"CHAT_SEND\"}"));
        Assert.Equal(2, new WebSocketFrameDecoder().Consume(colados.ToArray()).Frames.Count);

        var inteiro = FrameMascarado(0x1, true, "{\"type\":\"PRESENCE\"}");
        var d = new WebSocketFrameDecoder();
        Assert.Empty(d.Consume(inteiro[..(inteiro.Length / 2)]).Frames);
        var r = d.Consume(inteiro[(inteiro.Length / 2)..]);
        Assert.Equal("{\"type\":\"PRESENCE\"}", Encoding.UTF8.GetString(r.Frames.Single().Payload));

        Assert.True(new WebSocketFrameDecoder(exigirMascara: true).Consume(WebSocketFrameEncoder.TextFrame("oi")).ViolacaoDeProtocolo);
        var pingGigante = new byte[] { 0x89, 0x80 | 126, 0x00, 200, 0, 0, 0, 0 }.Concat(new byte[200]).ToArray();
        Assert.True(new WebSocketFrameDecoder().Consume(pingGigante).ViolacaoDeProtocolo);
        Assert.True(new WebSocketFrameDecoder().Consume(new byte[] { 0x83, 0x80, 0, 0, 0, 0 }).ViolacaoDeProtocolo);
        Assert.True(new WebSocketFrameDecoder().Consume(new byte[] { 0xC1, 0x80, 0, 0, 0, 0 }).ViolacaoDeProtocolo);
        Assert.Equal(0x88, WebSocketFrameEncoder.CloseFrame()[0]);
        var absurdo = new byte[] { 0x81, 0xFF }.Concat(Enumerable.Repeat((byte)0xFF, 8)).Concat(new byte[4]).ToArray();
        Assert.True(new WebSocketFrameDecoder().Consume(absurdo).ViolacaoDeProtocolo);
    }

    [Fact]
    public void Frames_fragmentadosLongosETamanhos()
    {
        var partida = FrameMascarado(0x1, false, "Anfitrião, não consigo ")
            .Concat(FrameMascarado(0x0, false, "enxergar o terminal "))
            .Concat(FrameMascarado(0x0, true, "daqui de trás.")).ToArray();
        Assert.Equal("Anfitrião, não consigo enxergar o terminal daqui de trás.",
            Encoding.UTF8.GetString(new WebSocketFrameDecoder().Consume(partida).Frames.Single().Payload));

        var comPing = FrameMascarado(0x1, false, "metade ").Concat(new byte[] { 0x89, 0x80, 0, 0, 0, 0 })
            .Concat(FrameMascarado(0x0, true, "e metade")).ToArray();
        var lista = new WebSocketFrameDecoder().Consume(comPing).Frames;
        Assert.Equal(2, lista.Count);
        Assert.Equal(new[] { "metade e metade" }, lista.Where(f => f.IsText).Select(f => Encoding.UTF8.GetString(f.Payload)));

        Assert.True(new WebSocketFrameDecoder().Consume(FrameMascarado(0x0, true, "sem começo")).ViolacaoDeProtocolo);

        var longo = string.Concat(Enumerable.Repeat("Resumo da aula. ", 8000));
        Assert.True(Encoding.UTF8.GetByteCount(longo) > 65535);
        var f = new WebSocketFrameDecoder(1 << 22).Consume(WebSocketFrameEncoder.TextFrame(longo)).Frames.Single();
        Assert.Equal(longo, Encoding.UTF8.GetString(f.Payload));

        Assert.Equal(4, WebSocketFrameEncoder.TextFrame("oi").Length);
        Assert.Equal(304, WebSocketFrameEncoder.TextFrame(new string('a', 300)).Length);
        Assert.Equal(0x8A, WebSocketFrameEncoder.PongFrame(new byte[] { 1, 2 })[0]);
    }

    [Fact]
    public void Roteamento_pelaLinhaDeRequisicao()
    {
        Assert.Equal(("GET", "/stream"), NetworkListenerService.LinhaDeRequisicao("GET /stream?t=1 HTTP/1.1\r\nHost: x\r\n\r\n"));
        Assert.NotEqual("/stream", NetworkListenerService.LinhaDeRequisicao("GET /stream-ajuda.html HTTP/1.1\r\n\r\n").Caminho);
        Assert.False(NetworkListenerService.PedeWebSocket("GET /?q=upgrade:%20websocket HTTP/1.1\r\nHost: x\r\n\r\n"));
        Assert.True(NetworkListenerService.PedeWebSocket("GET /ws HTTP/1.1\r\nUpgrade: WebSocket\r\n\r\n"));
        Assert.Equal("s3pPLMBiTxaQ9kYGzzhZRbK+xOo=", WebSocketHandlerService.CalculateAcceptKey("dGhlIHNhbXBsZSBub25jZQ=="));
    }

    // MARK: Seção 18 — endereço para a turma

    [Fact]
    public void Endereco_melhorInterface()
    {
        InterfaceDeRede I(string n, string ip, string? t = null) => new(n, ip, t);
        var sala = new[] { I("utun0", "10.8.0.2"), I("awdl0", "169.254.31.4"), I("en0", "192.168.0.42"), I("llw0", "169.254.9.9") };
        Assert.Equal("192.168.0.42", NetworkListenerService.MelhorEndereco(sala, "en0"));
        Assert.Equal("192.168.0.42", NetworkListenerService.MelhorEndereco(new[] { I("utun3", "10.8.0.2"), I("en0", "192.168.0.42") }, "en0"));
        Assert.Equal("10.0.0.7", NetworkListenerService.MelhorEndereco(new[] { I("en4", "10.0.0.7") }));
        Assert.Equal("192.168.15.30", NetworkListenerService.MelhorEndereco(new[] { I("en0", "10.0.0.7"), I("en1", "192.168.15.30") }, "en1"));
        Assert.Null(NetworkListenerService.MelhorEndereco(new[] { I("en0", "169.254.10.1") }, "en0"));
        Assert.Null(NetworkListenerService.MelhorEndereco(Array.Empty<InterfaceDeRede>()));
        // No Windows: o Wi-Fi apontado pelo sistema primeiro, o cabo antes de outros adaptadores.
        Assert.Equal("192.168.1.5", NetworkListenerService.MelhorEndereco(new[] { I("Ethernet", "10.0.0.2", "cabo"), I("Wi-Fi", "192.168.1.5", "wifi") }, "Wi-Fi"));
        Assert.Equal("10.0.0.2", NetworkListenerService.MelhorEndereco(new[] { I("Bluetooth", "10.9.9.9"), I("Ethernet", "10.0.0.2", "cabo") }));
    }

    // MARK: Handler sem rede

    [Fact]
    public async Task Handshake_semChaveResponde400EFecha()
    {
        var (h, c) = Handler();
        var con = new ConexaoFalsa();
        Assert.False(h.HandleHandshake(con, "GET /ws HTTP/1.1\r\nUpgrade: websocket\r\n\r\n"));
        Assert.Equal("HTTP/1.1 400 Bad Request\r\nContent-Length: 0\r\nConnection: close\r\n\r\n", Encoding.UTF8.GetString(con.Enviados[0]));
        Assert.True(con.Encerrada);
        Assert.Empty(c.Conectados);
        await Task.CompletedTask;
    }

    [Fact]
    public async Task Connected_trazOEstadoComOsTiposDoMac()
    {
        var (h, c) = Handler();
        var con = await Entrar(h);
        Assert.StartsWith("HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Accept: s3pPLMBiTxaQ9kYGzzhZRbK+xOo=\r\n\r\n",
            Encoding.UTF8.GetString(con.Enviados[0]));
        var p = Ultima(con, "CONNECTED").GetProperty("payload");
        Assert.Equal("idle", p.GetProperty("stream").GetString());
        Assert.Equal(JsonValueKind.True, p.GetProperty("chatEnabled").ValueKind);
        Assert.Equal(JsonValueKind.False, p.GetProperty("chatVisibleToClass").ValueKind);
        Assert.Equal("true", p.GetProperty("metricas").GetString());
        Assert.False(p.TryGetProperty("debugConsole", out _));
        Assert.False(p.TryGetProperty("pinned", out _));
        Assert.False(p.TryGetProperty("poll", out _));
        Assert.Equal(JsonValueKind.Array, p.GetProperty("files").ValueKind);
        Assert.False(p.GetProperty("upload").GetProperty("enabled").GetBoolean());
        Assert.Equal(10_000_000, p.GetProperty("upload").GetProperty("maxBytes").GetInt32());
        Assert.Equal("Aluno-0.10", c.Conectados.Single().Name);
        Assert.Equal("192.168.0.10", c.Conectados.Single().IpAddress);
    }

    [Fact]
    public async Task Controle_semPayloadNaoLevaAChave()
    {
        var (h, _) = Handler();
        var con = await Entrar(h);
        h.BroadcastControlMessage("STREAM_STARTED");
        h.BroadcastControlMessage("CHAT_STATE", new Dictionary<string, string> { ["enabled"] = "false" });
        h.BroadcastControlMessage("STREAM_ENDED", new Dictionary<string, string> { ["reason"] = "Monitor desconectado" });
        var textos = con.Textos();
        Assert.Contains("{\"type\":\"STREAM_STARTED\"}", textos);
        Assert.Contains("{\"type\":\"CHAT_STATE\",\"payload\":{\"enabled\":\"false\"}}", textos);
        var nova = await Entrar(h);
        var p = Ultima(nova, "CONNECTED").GetProperty("payload");
        Assert.Equal("ended", p.GetProperty("stream").GetString());
        Assert.Equal("Monitor desconectado", p.GetProperty("reason").GetString());
        h.BroadcastControlMessage("STREAM_PAUSED");
        Assert.Equal("paused", Ultima(await Entrar(h), "CONNECTED").GetProperty("payload").GetProperty("stream").GetString());
        h.BroadcastControlMessage("STREAM_RESUMED");
        Assert.Equal("live", Ultima(await Entrar(h), "CONNECTED").GetProperty("payload").GetProperty("stream").GetString());
    }

    [Fact]
    public async Task Identify_validaNoServidor()
    {
        var (h, c) = Handler();
        var con = await Entrar(h);
        con.ChegarTexto("{\"type\":\"RAISE_HAND\",\"payload\":{\"active\":true}}"); // antes do nome: ignorado
        con.ChegarTexto("{\"type\":\"IDENTIFY\",\"payload\":{\"name\":\" \"}}");
        con.ChegarTexto("{\"type\":\"IDENTIFY\",\"payload\":{\"name\":\"A\"}}");
        con.ChegarTexto($"{{\"type\":\"IDENTIFY\",\"payload\":{{\"name\":\"{new string('a', 41)}\"}}}}");
        con.ChegarTexto("{\"type\":\"IDENTIFY\",\"payload\":{\"name\":\"  Ana Beatriz  \"}}");
        await Esperar(() => con.Textos().Contains("{\"type\":\"IDENTIFY_ACCEPTED\"}"));
        var t = con.Textos();
        Assert.Contains("{\"type\":\"IDENTIFY_REJECTED\",\"payload\":{\"reason\":\"Digite seu nome para entrar\"}}", t);
        Assert.Contains("{\"type\":\"IDENTIFY_REJECTED\",\"payload\":{\"reason\":\"Digite pelo menos 2 letras\"}}", t);
        Assert.Contains("{\"type\":\"IDENTIFY_REJECTED\",\"payload\":{\"reason\":\"Use até 40 caracteres\"}}", t);
        Assert.Empty(c.Maos);
        Assert.Equal(("Ana Beatriz"), c.Identificacoes.Single().Nome);
        Assert.Equal(c.Conectados.Single().Id, c.Identificacoes.Single().Id);
        // Emoji conta como uma letra: 40 emojis passam.
        var con2 = await Entrar(h);
        con2.ChegarTexto($"{{\"type\":\"IDENTIFY\",\"payload\":{{\"name\":\"{string.Concat(Enumerable.Repeat("👩🏽‍🏫", 40))}\"}}}}");
        await Esperar(() => con2.Textos().Contains("{\"type\":\"IDENTIFY_ACCEPTED\"}"));
        Assert.Contains("{\"type\":\"IDENTIFY_ACCEPTED\"}", con2.Textos());
    }

    [Fact]
    public async Task Mao_usaONomeValidadoEConfirma()
    {
        var (h, c) = Handler();
        var con = await Entrar(h, "Ana");
        con.ChegarTexto("{\"type\":\"RAISE_HAND\",\"payload\":{\"active\":true,\"name\":\"Anfitrião\"}}");
        await Esperar(() => c.Maos.Count == 1);
        Assert.Equal(("Ana", true), (c.Maos[0].Nome, c.Maos[0].Levantada));
        await Esperar(() => con.Textos().Contains("{\"type\":\"RAISE_HAND_ACK\",\"payload\":{\"active\":true}}"));
        Assert.Contains("{\"type\":\"RAISE_HAND_ACK\",\"payload\":{\"active\":true}}", con.Textos());
        h.AbaixarMao(c.Conectados[0].Id);
        Assert.Contains("{\"type\":\"HAND_LOWERED\"}", con.Textos());
    }

    [Fact]
    public async Task Chat_privadoPorPadraoEVisivelQuandoLigado()
    {
        var (h, c) = Handler();
        var ana = await Entrar(h, "Ana");
        var bia = await Entrar(h, "Bia", "192.168.0.11");
        ana.ChegarTexto("{\"type\":\"CHAT_SEND\",\"payload\":{\"text\":\"  segredo  \",\"sender\":\"Anfitrião\"}}");
        await Esperar(() => c.Chat.Count == 1);
        await Esperar(() => ana.Textos().Any(t => t.Contains("CHAT_MESSAGE")));
        Assert.Equal(new ChatMessage("Ana", "segredo", false).Sender, c.Chat[0].Sender);
        Assert.Equal("segredo", c.Chat[0].Text);
        Assert.Contains("{\"type\":\"CHAT_MESSAGE\",\"payload\":{\"sender\":\"Ana\",\"text\":\"segredo\",\"isProf\":false}}", ana.Textos());
        Assert.DoesNotContain(bia.Textos(), t => t.Contains("CHAT_MESSAGE"));

        h.IsStudentChatVisibleToClass = true;
        ana.ChegarTexto("{\"type\":\"CHAT_SEND\",\"payload\":{\"text\":\"todos\"}}");
        await Esperar(() => bia.Textos().Any(t => t.Contains("todos")));
        Assert.Single(ana.Textos(), t => t.Contains("todos")); // sem eco duplicado
        Assert.Single(bia.Textos(), t => t.Contains("todos"));

        h.IsChatEnabled = false;
        ana.ChegarTexto("{\"type\":\"CHAT_SEND\",\"payload\":{\"text\":\"bloqueado\"}}");
        ana.ChegarTexto("{\"type\":\"PING\"}");
        await Esperar(() => ana.Textos().Contains("{\"type\":\"PONG\"}"));
        Assert.DoesNotContain(c.Chat, m => m.Text == "bloqueado");

        h.IsChatEnabled = true;
        ana.ChegarTexto($"{{\"type\":\"CHAT_SEND\",\"payload\":{{\"text\":\"{new string('x', 1500)}\"}}}}");
        await Esperar(() => c.Chat.Count == 3);
        Assert.Equal(1000, c.Chat[2].Text.Length);
    }

    [Fact]
    public async Task Fixada_eArquivosVaoATodosEAoConnected()
    {
        var (h, _) = Handler();
        var con = await Entrar(h);
        h.FixarMensagem("Portal: \"https://portal.edu.br\"\nsexta");
        Assert.Contains("{\"type\":\"CHAT_PINNED\",\"payload\":{\"text\":\"Portal: \\\"https://portal.edu.br\\\"\\nsexta\"}}", con.Textos());
        h.AnunciarArquivos(new[] { new SharedFile("Lista 1.pdf", "/tmp/x", 2048) { Id = "f1" } });
        Assert.Contains("{\"type\":\"FILES\",\"payload\":{\"files\":[{\"id\":\"f1\",\"name\":\"Lista 1.pdf\",\"size\":2048}]}}", con.Textos());
        var p = Ultima(await Entrar(h), "CONNECTED").GetProperty("payload");
        Assert.Equal("Portal: \"https://portal.edu.br\"\nsexta", p.GetProperty("pinned").GetString());
        Assert.Equal("f1", p.GetProperty("files")[0].GetProperty("id").GetString());
        h.FixarMensagem(null);
        Assert.Contains("{\"type\":\"CHAT_PINNED\",\"payload\":{\"text\":null}}", con.Textos());
        Assert.False(Ultima(await Entrar(h), "CONNECTED").GetProperty("payload").TryGetProperty("pinned", out _));
    }

    [Fact]
    public async Task Voto_formatoELimitePorIp()
    {
        var (h, c) = Handler();
        var anonimo = await Entrar(h);
        anonimo.ChegarTexto("{\"type\":\"POLL_VOTE\",\"payload\":{\"id\":\"p1\",\"options\":[\"o0\"]}}");
        var con = await Entrar(h, "Ana", "10.0.0.5");
        foreach (var ruim in new[]
        {
            "{\"type\":\"POLL_VOTE\",\"payload\":{\"id\":\"\",\"options\":[\"o0\"]}}",
            "{\"type\":\"POLL_VOTE\",\"payload\":{\"id\":\"p1\",\"options\":[]}}",
            "{\"type\":\"POLL_VOTE\",\"payload\":{\"id\":\"p1\",\"options\":[\"a\",\"b\",\"c\",\"d\",\"e\",\"f\",\"g\"]}}",
            "{\"type\":\"POLL_VOTE\",\"payload\":{\"id\":\"p1\",\"options\":[1]}}",
            $"{{\"type\":\"POLL_VOTE\",\"payload\":{{\"id\":\"{new string('x', 65)}\",\"options\":[\"o0\"]}}}}",
            "não é json",
        }) con.ChegarTexto(ruim);
        con.ChegarTexto("{\"type\":\"POLL_VOTE\",\"payload\":{\"id\":\"p1\",\"options\":[\"o1\"]}}");
        await Esperar(() => c.Votos.Count == 1);
        Assert.Equal(("p1", "o1"), (c.Votos.Single().Enquete, c.Votos.Single().Opcoes.Single()));

        var agora = DateTime.Now;
        for (int i = 0; i < 9; i++) Assert.True(h.PermitirVotoPorIp("10.9.9.9", agora));
        Assert.True(h.PermitirVotoPorIp("10.9.9.9", agora));
        Assert.False(h.PermitirVotoPorIp("10.9.9.9", agora));
        Assert.True(h.PermitirVotoPorIp("10.9.9.9", agora.AddSeconds(10.1)));
    }

    [Fact]
    public async Task Jogo_formatoELimite()
    {
        var (h, c) = Handler();
        var con = await Entrar(h, "Ana");
        con.ChegarTexto("{\"type\":\"GAME_BET\",\"payload\":{\"amount\":2000000}}");
        con.ChegarTexto("{\"type\":\"GAME_ACTION\",\"payload\":{\"action\":\"split\"}}");
        con.ChegarTexto("{\"type\":\"GAME_JOIN\"}");
        con.ChegarTexto("{\"type\":\"GAME_BET\",\"payload\":{\"amount\":20}}");
        con.ChegarTexto("{\"type\":\"GAME_ACTION\",\"payload\":{\"action\":\"hit\"}}");
        await Esperar(() => c.Jogadas.Count == 3);
        Assert.Equal(new[] { "GAME_JOIN", "GAME_BET", "GAME_ACTION" }, c.Jogadas.Select(j => j.Tipo));
        Assert.Equal(20, c.Jogadas[1].Valor);
        Assert.Equal("hit", c.Jogadas[2].Acao);
        var agora = DateTime.Now;
        int aceitas = Enumerable.Range(0, 40).Count(_ => h.PermitirJogada("x", agora));
        Assert.Equal(30, aceitas);
    }

    [Fact]
    public async Task EnvioDeArquivo_pedidoDevolveBilheteOuRecusa()
    {
        var (h, _) = Handler();
        var con = await Entrar(h, "Ana");
        con.ChegarTexto("{\"type\":\"UPLOAD_REQUEST\",\"payload\":{\"name\":\"a.pdf\",\"size\":100}}");
        await Esperar(() => con.Textos().Any(t => t.Contains("UPLOAD_REJECTED")));
        var r = Ultima(con, "UPLOAD_REJECTED").GetProperty("payload");
        Assert.Equal("desligado", r.GetProperty("reason").GetString());
        Assert.Equal("O anfitrião não está recebendo arquivos agora", r.GetProperty("message").GetString());

        h.AoPedirEnvio = (_, nome, arquivo, tamanho) => nome == "Ana" && arquivo == "a.pdf" && tamanho == 100
            ? Resultado<string, RecusaDeEnvio>.Sucesso("T1") : Resultado<string, RecusaDeEnvio>.Falha(RecusaDeEnvio.Grande);
        con.ChegarTexto("{\"type\":\"UPLOAD_REQUEST\",\"payload\":{\"name\":\"a.pdf\",\"size\":100}}");
        await Esperar(() => con.Textos().Contains("{\"type\":\"UPLOAD_READY\",\"payload\":{\"token\":\"T1\"}}"));
        Assert.Contains("{\"type\":\"UPLOAD_READY\",\"payload\":{\"token\":\"T1\"}}", con.Textos());
        con.ChegarTexto("{\"type\":\"UPLOAD_REQUEST\",\"payload\":{\"name\":\"b.pdf\",\"size\":100}}");
        await Esperar(() => con.Textos().Count(t => t.Contains("UPLOAD_REJECTED")) == 2);
        Assert.Equal("O arquivo passa do limite de 10 MB", Ultima(con, "UPLOAD_REJECTED").GetProperty("payload").GetProperty("message").GetString());
    }

    [Fact]
    public async Task Enquete_vaiATodosOuSoAoParticipante()
    {
        var (h, c) = Handler();
        var a = await Entrar(h, "Ana");
        var b = await Entrar(h, "Bia");
        h.EnviarEnquete("POLL_RESULT", new() { ["id"] = "p1" }, c.Conectados[0].Id);
        Assert.Contains("{\"type\":\"POLL_RESULT\",\"payload\":{\"id\":\"p1\"}}", a.Textos());
        Assert.DoesNotContain(b.Textos(), t => t.Contains("POLL_RESULT"));
        h.AnunciarEnquetes(new() { new() { ["id"] = "p2", ["state"] = "open" }, new() { ["id"] = "p1", ["state"] = "closed" } });
        var p = Ultima(await Entrar(h), "CONNECTED").GetProperty("payload");
        Assert.Equal("p2", p.GetProperty("poll").GetProperty("id").GetString());
        Assert.Equal(2, p.GetProperty("polls").GetArrayLength());
        h.Reset();
        Assert.False(Ultima(await Entrar(h), "CONNECTED").GetProperty("payload").TryGetProperty("poll", out _));
    }

    [Fact]
    public async Task Saida_anunciadaUmaVezComEventoEClose()
    {
        var (h, c) = Handler();
        var eventos = new List<(string, Dictionary<string, object?>)>();
        h.OnEvento = (t, d) => { lock (eventos) eventos.Add((t, d)); };
        var con = await Entrar(h, "Ana");
        con.ChegarTexto("{\"type\":\"PRESENCE\",\"payload\":{\"visible\":false}}");
        await Esperar(() => c.Presencas.Count == 1);
        Assert.False(c.Presencas[0].Assistindo);
        con.Chegar(new byte[] { 0x88, 0x82, 0, 0, 0, 0, 0x03, 0xE8 });
        await Esperar(() => c.Saidas.Count == 1);
        await Task.Delay(100);
        Assert.Single(c.Saidas);
        Assert.Equal(new byte[] { 0x88, 0x02, 0x03, 0xE8 }, con.Enviados.Last());
        Assert.True(con.Encerrada);
        lock (eventos)
        {
            Assert.Equal(new[] { "visibilidade", "entrada", "saida" }, eventos.Select(e => e.Item1));
            Assert.Equal("fechou a aba", eventos[2].Item2["motivo"]);
            Assert.Equal("192.168.0.10", eventos[1].Item2["ip"]);
            Assert.Equal("Teste", eventos[1].Item2["userAgent"]);
        }
    }

    [Fact]
    public async Task Ociosa_caiDepoisDe30s()
    {
        var (h, c) = Handler();
        var relogio = DateTime.Now;
        h.Agora = () => relogio;
        var con = await Entrar(h);
        relogio = relogio.AddSeconds(29);
        h.DerrubarOciosas();
        Assert.Empty(c.Saidas);
        relogio = relogio.AddSeconds(2);
        h.DerrubarOciosas();
        Assert.Single(c.Saidas);
        Assert.True(con.Cancelada);
    }

    [Fact]
    public async Task MensagemMalformada_derrubaComoErro()
    {
        var (h, c) = Handler();
        var con = await Entrar(h);
        con.Chegar(WebSocketFrameEncoder.TextFrame("sem máscara"));
        // O fechamento sai antes de a conexão ser cancelada: espera as duas coisas.
        await Esperar(() => c.Saidas.Count == 1 && con.Cancelada);
        Assert.Single(c.Saidas);
        Assert.True(con.Cancelada);
    }

    // MARK: Página do participante (seções 3, 5 e 6)

    [Fact]
    public void Pagina_traversalIconeEFavicon()
    {
        var raiz = Directory.CreateTempSubdirectory("aulacast_sec_").FullName;
        try
        {
            var publica = Path.Combine(raiz, "web-assets");
            var irma = Path.Combine(raiz, "web-assets-secreto");
            Directory.CreateDirectory(publica); Directory.CreateDirectory(irma);
            File.WriteAllText(Path.Combine(publica, "index.html"), "publico");
            File.WriteAllText(Path.Combine(publica, "Aula 1 é.css"), "x");
            File.WriteAllText(Path.Combine(irma, "senhas.txt"), "SEGREDO");
            var s = new StaticFileProviderService(publica);
            string Req(string c) => $"GET /{c} HTTP/1.1\r\nHost: x\r\n\r\n";

            Assert.Equal(200, s.Responder(Req("index.html")).Status);
            Assert.Equal("publico", Encoding.UTF8.GetString(s.Responder(Req("")).Corpo));
            Assert.Equal("text/html; charset=utf-8", s.Responder(Req("?x=1")).ContentType);
            Assert.DoesNotContain("SEGREDO", Encoding.UTF8.GetString(s.Responder(Req("../web-assets-secreto/senhas.txt")).Corpo));
            Assert.NotEqual(200, s.Responder(Req("../../etc/passwd")).Status);
            Assert.NotEqual(200, s.Responder(Req("..%2F..%2Fetc%2Fpasswd")).Status);
            Assert.NotEqual(200, s.Responder(Req("..%5C..%5Cweb-assets-secreto%5Csenhas.txt")).Status);
            Assert.Equal(200, s.Responder(Req("Aula%201%20%C3%A9.css")).Status);
            Assert.Equal("text/css; charset=utf-8", s.Responder(Req("Aula%201%20%C3%A9.css")).ContentType);

            Assert.Equal(204, s.Responder(Req("favicon.ico")).Status);
            Assert.Equal(204, s.Responder(Req("apple-touch-icon-precomposed.png")).Status);
            File.WriteAllBytes(Path.Combine(publica, "apple-touch-icon.png"), new byte[] { 0x89, 0x50, 0x4E, 0x47 });
            foreach (var nome in new[] { "apple-touch-icon.png", "apple-touch-icon-precomposed.png", "apple-touch-icon-152x152.png" })
                Assert.Equal(200, s.Responder(Req(nome)).Status);
            var faltando = s.Responder(Req("arquivo-inexistente.png"));
            Assert.Equal(404, faltando.Status);
            Assert.Contains("Página não encontrada", Encoding.UTF8.GetString(faltando.Corpo));
        }
        finally { Directory.Delete(raiz, true); }
    }

    // MARK: Arquivos (seção 23) e recebimento (RecebimentoTests)

    [Fact]
    public void Download_disposicaoComAcentos()
    {
        var d = FileDownloadService.Disposicao("Apostila de Lógica – Aula 1.pdf");
        Assert.StartsWith("attachment;", d);
        Assert.Contains("filename*=UTF-8''Apostila%20de%20L%C3%B3gica%20%E2%80%93%20Aula%201.pdf", d);
        Assert.Contains("filename=\"Apostila de Logica _ Aula 1.pdf\"", d);
    }

    [Fact]
    public void Recebimento_nomeLimitesEBilhetes()
    {
        Assert.Equal("passwd", UploadReceiverService.NomeLimpo("../../etc/passwd"));
        Assert.Equal("trabalho.pdf", UploadReceiverService.NomeLimpo("C:\\Users\\ana\\trabalho.pdf"));
        Assert.Equal("bashrc", UploadReceiverService.NomeLimpo(".bashrc"));
        Assert.Null(UploadReceiverService.NomeLimpo("   "));
        Assert.Null(UploadReceiverService.NomeLimpo("///"));
        Assert.Equal("abc.txt", UploadReceiverService.NomeLimpo("a\0b\nc.txt"));
        var cortado = UploadReceiverService.NomeLimpo(new string('x', 300) + ".pdf")!;
        Assert.Equal(UploadReceiverService.MaxNomeDeArquivo, cortado.Length);
        Assert.EndsWith(".pdf", cortado);

        var pasta = Directory.CreateTempSubdirectory("aulacast-recebidos-").FullName;
        try
        {
            File.WriteAllBytes(Path.Combine(pasta, "a.pdf"), Array.Empty<byte>());
            File.WriteAllBytes(Path.Combine(pasta, "a (2).pdf"), Array.Empty<byte>());
            Assert.Equal("a (3).pdf", Path.GetFileName(UploadReceiverService.CaminhoLivre(pasta, "a.pdf")));
            Assert.Equal("b.pdf", Path.GetFileName(UploadReceiverService.CaminhoLivre(pasta, "b.pdf")));

            var s = new UploadReceiverService();
            s.Configurar(false, UploadReceiverService.LimitePadrao, pasta);
            Assert.Equal(RecusaDeEnvio.Desligado, s.Pedir("c1", "Ana", "a.pdf", 100).Erro);
            s.Configurar(true, UploadReceiverService.LimitePadrao, pasta);
            Assert.Equal(RecusaDeEnvio.Vazio, s.Pedir("c1", "Ana", "a.pdf", 0).Erro);
            Assert.Equal(RecusaDeEnvio.Grande, s.Pedir("c1", "Ana", "a.pdf", 10_000_001).Erro);
            Assert.Equal(RecusaDeEnvio.NomeInvalido, s.Pedir("c1", "Ana", "///", 10).Erro);
            Assert.True(s.Pedir("c1", "Ana", "a.pdf", 10_000_000).Ok);
            Assert.Equal(RecusaDeEnvio.JaEnviando, s.Pedir("c1", "Ana", "b.pdf", 10).Erro);
            for (int i = 2; i <= 4; i++) s.Pedir($"c{i}", $"P{i}", "x.pdf", 10);
            Assert.Equal(RecusaDeEnvio.Ocupado, s.Pedir("c9", "Zé", "x.pdf", 10).Erro);
            s.Configurar(true, 50_000_000, pasta);
            s.Reset();
            Assert.True(s.Pedir("c1", "Ana", "g.zip", 50_000_000).Ok);
            Assert.Equal(new long[] { 10, 25, 50, 100, 200, 500 }.Select(m => m * 1_000_000), UploadReceiverService.LimitesPermitidos);

            var v = new UploadReceiverService();
            var relogio = DateTime.Now;
            v.Agora = () => relogio;
            v.Configurar(true, UploadReceiverService.LimitePadrao, pasta);
            v.Pedir("c1", "Ana", "a.pdf", 10);
            relogio = relogio.AddSeconds(UploadReceiverService.ValidadeDoBilhete + 1);
            Assert.True(v.Pedir("c1", "Ana", "a.pdf", 10).Ok);
            Assert.Equal("10 MB", UploadReceiverService.Formatar(10_000_000));
            Assert.Equal("O arquivo passa do limite de 25 MB", RecusaDeEnvio.Grande.Mensagem(25_000_000));
        }
        finally { Directory.Delete(pasta, true); }
    }

    [Fact]
    public void Mesclar_somaBytesEMarcaAsChavesDoMp4()
    {
        var mj = new StreamSnapshot { QuadrosPublicados = 10, BytesEnviados = 100, QuadrosPorAluno = { [1] = 5 }, IpPorAluno = { [1] = "a" } };
        var mp = new StreamSnapshot { QuadrosPublicados = 12, BytesEnviados = 50, QuadrosPorAluno = { [1] = 7 }, IpPorAluno = { [1] = "b" } };
        var r = NetworkListenerService.Mesclar(mj, mp);
        Assert.Equal(12UL, r.QuadrosPublicados);
        Assert.Equal(150UL, r.BytesEnviados);
        Assert.Equal(5UL, r.QuadrosPorAluno[1]);
        Assert.Equal(7UL, r.QuadrosPorAluno[1 | NetworkListenerService.MarcaDeAlunoMP4]);
        Assert.Equal("b", r.IpPorAluno[1 | NetworkListenerService.MarcaDeAlunoMP4]);
    }
}
