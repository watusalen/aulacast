using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using AulaCast.Core;
using Xunit;

namespace AulaCast.Core.Tests;

[CollectionDefinition("rede", DisableParallelization = true)]
public class ColecaoDeRede { }

/// Ponta a ponta com clientes independentes (o `ClientWebSocket` e o `HttpClient` do .NET), como o
/// navegador faria: handshake, máscara, CLOSE, IDENTIFY, chat, enquete, 21, envio e download.
[Collection("rede")]
public sealed class ServidorE2ETests : IDisposable
{
    private readonly string pasta = Directory.CreateTempSubdirectory("aulacast-e2e-").FullName;
    private readonly List<NetworkListenerService> servidores = new();
    private static readonly HttpClient http = new() { Timeout = TimeSpan.FromSeconds(10) };

    public void Dispose()
    {
        foreach (var s in servidores) s.Stop();
        try { Directory.Delete(pasta, true); } catch { }
    }

    private static string WebAssets()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d is not null && !Directory.Exists(Path.Combine(d.FullName, "src", "web-assets"))) d = d.Parent;
        return d is null ? Path.GetTempPath() : Path.Combine(d.FullName, "src", "web-assets");
    }

    private (NetworkListenerService, Coletor) Subir(string? webAssets = null)
    {
        var s = new NetworkListenerService(0, webAssets ?? WebAssets(), vigiarOciosas: false) { DiretorioDeMetricas = Path.Combine(pasta, "metricas") };
        var c = new Coletor();
        s.ClientObserver = c; s.PresenceObserver = c; s.ChatObserver = c; s.HandRaiseObserver = c; s.PollObserver = c; s.GameObserver = c;
        s.WebSocket.ConsoleDeMetricas = false;
        s.Start();
        Assert.True(s.IsRunning);
        Assert.NotEqual(0, s.Port);
        servidores.Add(s);
        return (s, c);
    }

    private static async Task<ClientWebSocket> Conectar(int porta)
    {
        var ws = new ClientWebSocket();
        ws.Options.KeepAliveInterval = TimeSpan.Zero;
        using var limite = new CancellationTokenSource(5000);
        await ws.ConnectAsync(new Uri($"ws://127.0.0.1:{porta}/ws"), limite.Token);
        return ws;
    }

    private static async Task Mandar(ClientWebSocket ws, string json) =>
        await ws.SendAsync(Encoding.UTF8.GetBytes(json), WebSocketMessageType.Text, true, CancellationToken.None);

    private static async Task<string?> Receber(ClientWebSocket ws, int ms = 5000)
    {
        using var limite = new CancellationTokenSource(ms);
        var buffer = new byte[1 << 20];
        var tudo = new MemoryStream();
        try
        {
            while (true)
            {
                var r = await ws.ReceiveAsync(buffer, limite.Token);
                if (r.MessageType == WebSocketMessageType.Close) return null;
                tudo.Write(buffer, 0, r.Count);
                if (r.EndOfMessage) return Encoding.UTF8.GetString(tudo.ToArray());
            }
        }
        catch (OperationCanceledException) { return null; }
    }

    private static async Task<JsonElement?> Aguardar(ClientWebSocket ws, string tipo)
    {
        for (int i = 0; i < 20; i++)
        {
            var t = await Receber(ws);
            if (t is null) return null;
            var e = JsonDocument.Parse(t).RootElement;
            if (e.GetProperty("type").GetString() == tipo) return e;
        }
        return null;
    }

    [Fact]
    public async Task Participante_identificaConversaVotaEJoga()
    {
        var (s, c) = Subir();
        using var ws = await Conectar(s.Port);
        var boasVindas = await Aguardar(ws, "CONNECTED");
        Assert.NotNull(boasVindas);
        Assert.Equal("idle", boasVindas!.Value.GetProperty("payload").GetProperty("stream").GetString());

        await Mandar(ws, "{\"type\":\"RAISE_HAND\",\"payload\":{\"active\":true}}");
        await Mandar(ws, "{\"type\":\"IDENTIFY\",\"payload\":{\"name\":\"Ana Beatriz\"}}");
        Assert.NotNull(await Aguardar(ws, "IDENTIFY_ACCEPTED"));
        Assert.Equal("Ana Beatriz", c.Identificacoes.Single().Nome);
        Assert.Equal(c.Conectados.Single().Id, c.Identificacoes.Single().Id);
        Assert.Equal("127.0.0.1", c.Conectados.Single().IpAddress);

        await Mandar(ws, "{\"type\":\"RAISE_HAND\",\"payload\":{\"active\":true}}");
        var ack = await Aguardar(ws, "RAISE_HAND_ACK");
        Assert.True(ack!.Value.GetProperty("payload").GetProperty("active").GetBoolean());

        await Mandar(ws, "{\"type\":\"CHAT_SEND\",\"payload\":{\"text\":\"Oi, anfitrião\"}}");
        var eco = await Aguardar(ws, "CHAT_MESSAGE");
        Assert.Equal("Ana Beatriz", eco!.Value.GetProperty("payload").GetProperty("sender").GetString());
        Assert.False(eco.Value.GetProperty("payload").GetProperty("isProf").GetBoolean());
        await ServidorTests.Esperar(() => c.Chat.Count == 1);
        Assert.Equal("Oi, anfitrião", c.Chat.Single().Text);

        s.BroadcastChatMessage(new ChatMessage("Anfitrião", "Bem-vindos", true));
        var doAnfitriao = await Aguardar(ws, "CHAT_MESSAGE");
        Assert.True(doAnfitriao!.Value.GetProperty("payload").GetProperty("isProf").GetBoolean());

        s.SendPollMessage("POLL_OPENED", new() { ["id"] = "p1", ["question"] = "Tudo certo?", ["options"] = new[] { new Dictionary<string, object?> { ["id"] = "o0", ["text"] = "Sim" } } }, null);
        var aberta = await Aguardar(ws, "POLL_OPENED");
        Assert.Equal("Tudo certo?", aberta!.Value.GetProperty("payload").GetProperty("question").GetString());
        await Mandar(ws, "{\"type\":\"POLL_VOTE\",\"payload\":{\"id\":\"p1\",\"options\":[\"o0\"]}}");
        await ServidorTests.Esperar(() => c.Votos.Count == 1);
        Assert.Equal("o0", c.Votos.Single().Opcoes.Single());

        await Mandar(ws, "{\"type\":\"GAME_JOIN\"}");
        await Mandar(ws, "{\"type\":\"GAME_BET\",\"payload\":{\"amount\":20}}");
        await Mandar(ws, "{\"type\":\"GAME_ACTION\",\"payload\":{\"action\":\"stand\"}}");
        await ServidorTests.Esperar(() => c.Jogadas.Count == 3);
        Assert.Equal(new[] { "GAME_JOIN", "GAME_BET", "GAME_ACTION" }, c.Jogadas.Select(j => j.Tipo));
        s.SendGameMessage("GAME_STATE", new() { ["fase"] = "apostas" }, c.Conectados[0].Id);
        Assert.NotNull(await Aguardar(ws, "GAME_STATE"));

        await Mandar(ws, "{\"type\":\"PING\"}");
        Assert.NotNull(await Aguardar(ws, "PONG"));

        s.BroadcastControlMessage("CHAT_VISIBILITY", new Dictionary<string, string> { ["visible"] = "true" });
        var vis = await Aguardar(ws, "CHAT_VISIBILITY");
        Assert.Equal("true", vis!.Value.GetProperty("payload").GetProperty("visible").GetString());

        // CLOSE limpo: o servidor devolve o CLOSE e anuncia a saída uma vez só.
        await ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "tchau", new CancellationTokenSource(5000).Token);
        Assert.Equal(WebSocketCloseStatus.NormalClosure, ws.CloseStatus);
        await ServidorTests.Esperar(() => c.Saidas.Count == 1);
        await Task.Delay(200);
        Assert.Single(c.Saidas);
    }

    [Fact]
    public async Task Connected_repeteOEstadoParaQuemChegaDepois()
    {
        var (s, _) = Subir();
        s.IsChatEnabled = false;
        s.IsStudentChatVisibleToClass = true;
        s.BroadcastControlMessage("STREAM_ENDED", new Dictionary<string, string> { ["reason"] = "Monitor desconectado" });
        s.UpdatePinnedMessage("Prova na sexta");
        s.ConfigurarRecebimento(true, 25_000_000, pasta);
        using var ws = await Conectar(s.Port);
        var p = (await Aguardar(ws, "CONNECTED"))!.Value.GetProperty("payload");
        Assert.False(p.GetProperty("chatEnabled").GetBoolean());
        Assert.True(p.GetProperty("chatVisibleToClass").GetBoolean());
        Assert.Equal("ended", p.GetProperty("stream").GetString());
        Assert.Equal("Monitor desconectado", p.GetProperty("reason").GetString());
        Assert.Equal("Prova na sexta", p.GetProperty("pinned").GetString());
        Assert.True(p.GetProperty("upload").GetProperty("enabled").GetBoolean());
        Assert.Equal(25_000_000, p.GetProperty("upload").GetProperty("maxBytes").GetInt32());
    }

    [Fact]
    public async Task Envio_doParticipanteAoAnfitriao()
    {
        var (s, _) = Subir();
        var recebidos = new List<ArquivoRecebido>();
        var andamento = new List<EnvioEmAndamento>();
        s.OnArquivoRecebido = a => { lock (recebidos) recebidos.Add(a); };
        s.OnEnvioEmAndamento = e => { lock (andamento) andamento.Add(e); };
        var destino = Path.Combine(pasta, "Recebidos");
        s.ConfigurarRecebimento(true, UploadReceiverService.LimitePadrao, destino);

        using var ws = await Conectar(s.Port);
        await Aguardar(ws, "CONNECTED");
        await Mandar(ws, "{\"type\":\"IDENTIFY\",\"payload\":{\"name\":\"Ana\"}}");
        await Aguardar(ws, "IDENTIFY_ACCEPTED");
        var conteudo = Enumerable.Range(0, 300_000).Select(i => (byte)(i % 251)).ToArray();
        await Mandar(ws, $"{{\"type\":\"UPLOAD_REQUEST\",\"payload\":{{\"name\":\"Trabalho final.pdf\",\"size\":{conteudo.Length}}}}}");
        var pronto = await Aguardar(ws, "UPLOAD_READY");
        var token = pronto!.Value.GetProperty("payload").GetProperty("token").GetString();

        var resposta = await http.PostAsync($"http://127.0.0.1:{s.Port}/upload/{token}", new ByteArrayContent(conteudo));
        Assert.Equal(HttpStatusCode.OK, resposta.StatusCode);
        Assert.Equal("{\"ok\":true}", await resposta.Content.ReadAsStringAsync());
        await ServidorTests.Esperar(() => recebidos.Count == 1);
        var arquivo = recebidos.Single();
        Assert.Equal("Trabalho final.pdf", arquivo.Nome);
        Assert.Equal("Ana", arquivo.De);
        Assert.Equal(conteudo, File.ReadAllBytes(arquivo.Caminho));
        Assert.Equal(Path.Combine(destino, DateTime.Now.ToString("yyyy-MM-dd"), "Ana"), Path.GetDirectoryName(arquivo.Caminho));
        lock (andamento) Assert.False(andamento.Last().Andando);

        // Bilhete de uso único.
        var repetido = await http.PostAsync($"http://127.0.0.1:{s.Port}/upload/{token}", new ByteArrayContent(conteudo));
        Assert.Equal(HttpStatusCode.Forbidden, repetido.StatusCode);
        Assert.Equal("{\"ok\":false,\"erro\":\"Envio não autorizado\"}", await repetido.Content.ReadAsStringAsync());

        // Tamanho diferente do combinado.
        await Mandar(ws, "{\"type\":\"UPLOAD_REQUEST\",\"payload\":{\"name\":\"b.txt\",\"size\":10}}");
        var outro = (await Aguardar(ws, "UPLOAD_READY"))!.Value.GetProperty("payload").GetProperty("token").GetString();
        var errado = await http.PostAsync($"http://127.0.0.1:{s.Port}/upload/{outro}", new ByteArrayContent(new byte[5]));
        Assert.Equal(HttpStatusCode.BadRequest, errado.StatusCode);
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(arquivo.Caminho)!, "*.parte", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task Download_inteiroEmPedacosE404()
    {
        var (s, _) = Subir();
        var stats = new List<FileDownloadStats>();
        s.OnFileDownloadUpdate = e => { lock (stats) stats.Add(e); };
        var apostila = Path.Combine(pasta, "Apostila de Lógica – Aula 1.pdf");
        var conteudo = Enumerable.Range(0, 5000).Select(i => (byte)(i % 251)).ToArray();
        File.WriteAllBytes(apostila, conteudo);
        var grande = Path.Combine(pasta, "projeto.zip");
        var conteudoGrande = Enumerable.Range(0, 5 * 1024 * 1024).Select(i => (byte)(i * 7 % 256)).ToArray();
        File.WriteAllBytes(grande, conteudoGrande);
        var lista = new List<SharedFile> { new("Apostila de Lógica – Aula 1.pdf", apostila, conteudo.Length), new("projeto.zip", grande, conteudoGrande.Length) };

        using var ws = await Conectar(s.Port);
        await Aguardar(ws, "CONNECTED");
        s.UpdateSharedFiles(lista);
        var files = await Aguardar(ws, "FILES");
        Assert.Contains("projeto.zip", files!.Value.GetRawText());

        var r = await http.GetAsync($"http://127.0.0.1:{s.Port}/arquivos/{lista[0].Id}");
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal(conteudo, await r.Content.ReadAsByteArrayAsync());
        var disp = string.Join("", r.Content.Headers.GetValues("Content-Disposition"));
        Assert.Contains("filename*=UTF-8''Apostila%20de%20L%C3%B3gica%20%E2%80%93%20Aula%201.pdf", disp);
        Assert.Equal("application/octet-stream", r.Content.Headers.ContentType!.MediaType);

        Assert.Equal(conteudoGrande, await http.GetByteArrayAsync($"http://127.0.0.1:{s.Port}/arquivos/{lista[1].Id}"));
        Assert.Equal(HttpStatusCode.NotFound, (await http.GetAsync($"http://127.0.0.1:{s.Port}/arquivos/{Guid.NewGuid()}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await http.GetAsync($"http://127.0.0.1:{s.Port}/arquivos/..%2F..%2Fetc%2Fpasswd")).StatusCode);
        await ServidorTests.Esperar(() => { lock (stats) return stats.Count(x => x.FileId == lista[1].Id && x.Concluidos == 1) > 0; });
        lock (stats) Assert.Contains(stats, x => x.FileId == lista[0].Id && x.Concluidos == 1 && x.EmAndamento == 0);

        s.UpdateSharedFiles(lista.Skip(1).ToList());
        Assert.Equal(HttpStatusCode.NotFound, (await http.GetAsync($"http://127.0.0.1:{s.Port}/arquivos/{lista[0].Id}")).StatusCode);
        File.Delete(grande);
        Assert.Equal(HttpStatusCode.NotFound, (await http.GetAsync($"http://127.0.0.1:{s.Port}/arquivos/{lista[1].Id}")).StatusCode);
    }

    [Fact]
    public async Task Pagina_doParticipanteEVideo()
    {
        var (s, _) = Subir();
        var index = await http.GetAsync($"http://127.0.0.1:{s.Port}/");
        Assert.Equal(HttpStatusCode.OK, index.StatusCode);
        Assert.Equal("text/html", index.Content.Headers.ContentType!.MediaType);
        Assert.Contains("<html", await index.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);
        Assert.Equal(HttpStatusCode.NotFound, (await http.GetAsync($"http://127.0.0.1:{s.Port}/nao-existe")).StatusCode);

        // MJPEG: o quadro publicado sai como parte do multipart.
        using var mjpeg = await http.GetAsync($"http://127.0.0.1:{s.Port}/stream", HttpCompletionOption.ResponseHeadersRead);
        Assert.Equal("multipart/x-mixed-replace", mjpeg.Content.Headers.ContentType!.MediaType);
        var corpo = await mjpeg.Content.ReadAsStreamAsync();
        s.BroadcastFrame(new byte[] { 0xFF, 0xD8, 0xFF, 0xD9 });
        var lido = await LerAte(corpo, "\r\n\r\n", 4);
        Assert.StartsWith("--frame\r\nContent-Type: image/jpeg\r\nContent-Length: 4\r\n\r\n", Encoding.ASCII.GetString(lido));
        await ServidorTests.Esperar(() => s.ActiveStreamCount == 1);
        Assert.Equal(1, s.ActiveStreamCount);

        // H.264: pede quadro-chave ao participante novo e entrega init + fragmento em ordem.
        var pedidos = 0;
        s.OnVideoViewerNeedsKeyFrame = () => Interlocked.Increment(ref pedidos);
        using var mp4 = await http.GetAsync($"http://127.0.0.1:{s.Port}/stream.mp4", HttpCompletionOption.ResponseHeadersRead);
        Assert.Equal("video/mp4", mp4.Content.Headers.ContentType!.MediaType);
        await ServidorTests.Esperar(() => pedidos == 1);
        Assert.Equal(1, pedidos);
        s.BroadcastVideoFragment(Encoding.ASCII.GetBytes("INIT"), true, false);
        s.BroadcastVideoFragment(Encoding.ASCII.GetBytes("P0"), false, false); // antes do quadro-chave: não vai
        s.BroadcastVideoFragment(Encoding.ASCII.GetBytes("KEY1"), false, true);
        var fluxo = await mp4.Content.ReadAsStreamAsync();
        var bytes = new byte[8];
        int total = 0;
        using var limite = new CancellationTokenSource(5000);
        while (total < 8) total += await fluxo.ReadAsync(bytes.AsMemory(total), limite.Token);
        Assert.Equal("INITKEY1", Encoding.ASCII.GetString(bytes));
    }

    private static async Task<byte[]> LerAte(Stream s, string marca, int extra)
    {
        var lidos = new List<byte>();
        var b = new byte[1];
        using var limite = new CancellationTokenSource(5000);
        while (!Encoding.ASCII.GetString(lidos.ToArray()).Contains(marca)) { if (await s.ReadAsync(b, limite.Token) == 0) break; lidos.Add(b[0]); }
        for (int i = 0; i < extra && await s.ReadAsync(b, limite.Token) > 0; i++) lidos.Add(b[0]);
        return lidos.ToArray();
    }

    [Fact]
    public async Task Rede_handshakePartidoEReinicio()
    {
        var (s, c) = Subir(pasta);
        s.Start(); // segundo Start não derruba nada
        Assert.True(s.IsRunning);

        using var tcp = new TcpClient();
        await tcp.ConnectAsync(IPAddress.Loopback, s.Port);
        var fluxo = tcp.GetStream();
        await fluxo.WriteAsync(Encoding.ASCII.GetBytes($"GET /ws HTTP/1.1\r\nHost: 127.0.0.1:{s.Port}\r\nUpgr"));
        await Task.Delay(250);
        await fluxo.WriteAsync(Encoding.ASCII.GetBytes("ade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Key: dGhlIHNhbXBsZSBub25jZQ==\r\nSec-WebSocket-Version: 13\r\n\r\n"));
        var resposta = Encoding.UTF8.GetString(await LerAte(fluxo, "\r\n\r\n", 0));
        Assert.Contains("101 Switching Protocols", resposta);
        Assert.Contains("s3pPLMBiTxaQ9kYGzzhZRbK+xOo=", resposta);

        // Queda sem CLOSE (aba morta): sai uma vez, com motivo.
        tcp.Close();
        await ServidorTests.Esperar(() => c.Saidas.Count == 1);
        await Task.Delay(200);
        Assert.Single(c.Saidas);

        // Requisição com cabeçalho grande demais: conexão fechada sem resposta.
        using var abuso = new TcpClient();
        await abuso.ConnectAsync(IPAddress.Loopback, s.Port);
        var f2 = abuso.GetStream();
        try { await f2.WriteAsync(Encoding.ASCII.GetBytes("GET / HTTP/1.1\r\nX: " + new string('a', 70 * 1024))); } catch (IOException) { }
        var lixo = new byte[16];
        int n;
        try { n = await f2.ReadAsync(lixo, new CancellationTokenSource(3000).Token); } catch (IOException) { n = 0; }
        Assert.Equal(0, n);
    }

    [Fact]
    public async Task Porta_ocupadaAvisaEReservaDepoisDeTresFalhas()
    {
        using var intruso = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        if (OperatingSystem.IsWindows()) intruso.ExclusiveAddressUse = true;
        intruso.Bind(new IPEndPoint(IPAddress.Any, 0));
        intruso.Listen();
        var ocupada = ((IPEndPoint)intruso.LocalEndPoint!).Port;
        Assert.False(NetworkListenerService.PortaLivre(ocupada));

        // Sem reserva: a falha chega pelo aviso e o servidor não finge estar no ar.
        var avisos = new List<string>();
        var semReserva = new NetworkListenerService(ocupada, pasta, vigiarOciosas: false) { OnFailure = m => { lock (avisos) avisos.Add(m); } };
        semReserva.Start();
        Assert.False(semReserva.IsRunning);
        await ServidorTests.Esperar(() => avisos.Count == 1);
        Assert.Equal($"Outro aplicativo está usando a conexão necessária (porta {ocupada}). Feche-o: o AulaCast tenta de novo sozinho", avisos.Single());

        // Com reserva: duas recusas (a sala tenta de novo), na terceira sobe na reserva.
        int reserva;
        using (var l = new TcpListener(IPAddress.Loopback, 0)) { l.Start(); reserva = ((IPEndPoint)l.LocalEndpoint).Port; l.Stop(); }
        var s = new NetworkListenerService(ocupada, pasta, reserva, vigiarOciosas: false) { EsperaEntreTentativas = 0 };
        servidores.Add(s);
        Assert.Throws<PortaPreferidaOcupadaException>(() => s.Start());
        Assert.Throws<PortaPreferidaOcupadaException>(() => s.Start());
        Assert.Equal(ocupada, s.Port);
        s.Start();
        Assert.True(s.IsRunning);
        Assert.Equal(reserva, s.Port);
        Assert.Equal(HttpStatusCode.NotFound, (await http.GetAsync($"http://127.0.0.1:{reserva}/nao-existe")).StatusCode);
    }
}
