using System.Net;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using AulaCast.Core;
using AulaCast.Core.Jogo;
using Xunit;

namespace AulaCast.Core.Tests;

/// Ponta a ponta com o app inteiro: o `MainViewModel` de verdade sobre o servidor de verdade (porta livre),
/// e um `ClientWebSocket` no papel do navegador. Cobre o caminho que o anfitrião vê: o participante entra,
/// conversa, vota na enquete, joga uma rodada de 21, envia um arquivo e baixa o que foi compartilhado.
[Collection("rede")]
public sealed class AppE2ETests : IDisposable
{
    private readonly string pasta = Directory.CreateTempSubdirectory("aulacast-app-e2e-").FullName;
    private readonly NetworkListenerService servidor;
    private readonly MainViewModel vm;
    private static readonly HttpClient http = new() { Timeout = TimeSpan.FromSeconds(10) };
    private readonly Action<Action> despachanteAnterior = Despachante.NaTela;
    private readonly object fila = new();

    public AppE2ETests()
    {
        // Como a fila da tela do app: uma ação de cada vez, mesmo vindo de conexões diferentes.
        Despachante.NaTela = a => { lock (fila) a(); };
        servidor = new NetworkListenerService(0, WebAssets(), vigiarOciosas: false) { DiretorioDeMetricas = Path.Combine(pasta, "metricas") };
        servidor.WebSocket.ConsoleDeMetricas = false;
        vm = new MainViewModel(new FakeCaptureService(), new FakeEncoder(), servidor)
        {
            PastaDasChamadas = Path.Combine(pasta, "Chamadas"),
            PastaDasEnquetes = Path.Combine(pasta, "Enquetes"),
            PastaDosRecebidos = Path.Combine(pasta, "Recebidos"),
        };
        vm.RecebimentoLigado = true;   // aplica a pasta dos recebidos no servidor
        // A banca joga num ritmo curto; os prazos de aposta, jogada e entre rodadas ficam com o teste.
        vm.Jogo.Agendar = (segundos, acao) =>
        {
            if (segundos == JogoManagerService.RitmoDaBanca) _ = Task.Delay(20).ContinueWith(_ => Despachante.NaTela(acao));
        };
    }

    public void Dispose()
    {
        servidor.Stop();
        Despachante.NaTela = despachanteAnterior;
        try { Directory.Delete(pasta, true); } catch { }
    }

    private static string WebAssets()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d is not null && !Directory.Exists(Path.Combine(d.FullName, "src", "web-assets"))) d = d.Parent;
        return d is null ? Path.GetTempPath() : Path.Combine(d.FullName, "src", "web-assets");
    }

    private static async Task Mandar(ClientWebSocket ws, string json) =>
        await ws.SendAsync(Encoding.UTF8.GetBytes(json), WebSocketMessageType.Text, true, CancellationToken.None);

    private static async Task<string?> Receber(ClientWebSocket ws)
    {
        using var limite = new CancellationTokenSource(5000);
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

    /// A primeira mensagem do tipo que satisfaz a condição (até 40 mensagens).
    private static async Task<JsonElement> Aguardar(ClientWebSocket ws, string tipo, Func<JsonElement, bool>? condicao = null)
    {
        for (var i = 0; i < 40; i++)
        {
            var t = await Receber(ws);
            Assert.NotNull(t);
            var e = JsonDocument.Parse(t!).RootElement;
            if (e.GetProperty("type").GetString() == tipo && (condicao?.Invoke(e) ?? true)) return e;
        }
        throw new Xunit.Sdk.XunitException($"{tipo} não chegou");
    }

    private async Task<ClientWebSocket> Conectar(string ip = "127.0.0.1")
    {
        var ws = new ClientWebSocket();
        ws.Options.KeepAliveInterval = TimeSpan.Zero;
        // Sai do endereço pedido: no loopback o sistema usaria 127.0.0.1 para qualquer destino.
        var handler = new SocketsHttpHandler
        {
            ConnectCallback = async (contexto, ct) =>
            {
                var socket = new System.Net.Sockets.Socket(System.Net.Sockets.SocketType.Stream, System.Net.Sockets.ProtocolType.Tcp) { NoDelay = true };
                socket.Bind(new IPEndPoint(IPAddress.Parse(ip), 0));
                await socket.ConnectAsync(IPAddress.Parse(ip), contexto.DnsEndPoint.Port, ct);
                return new System.Net.Sockets.NetworkStream(socket, ownsSocket: true);
            },
        };
        await ws.ConnectAsync(new Uri($"ws://{ip}:{servidor.Port}/ws"), new HttpMessageInvoker(handler), new CancellationTokenSource(5000).Token);
        await Aguardar(ws, "CONNECTED");
        return ws;
    }

    /// Como a página: aposta quando pode, para quando é a vez, até o fim da rodada (devolve o estado final).
    private static async Task<string> JogarUmaRodada(ClientWebSocket ws)
    {
        var apostou = false;
        while (true)
        {
            var estado = (await Aguardar(ws, "GAME_STATE")).GetRawText();
            if (estado.Contains("\"fase\":\"fim\"")) return estado;
            if (!apostou && estado.Contains("\"podeApostar\":true"))
            {
                apostou = true;
                await Mandar(ws, "{\"type\":\"GAME_BET\",\"payload\":{\"amount\":20}}");
            }
            else if (estado.Contains("\"parar\":true"))
                await Mandar(ws, "{\"type\":\"GAME_ACTION\",\"payload\":{\"action\":\"stand\"}}");
        }
    }

    [Fact]
    public async Task Participante_entraConversaVotaJogaEnviaEBaixa()
    {
        vm.AbrirSala();
        Assert.True(vm.IsRoomOpen);
        Assert.NotEqual(0, servidor.Port);

        using var ws = await Conectar();

        // IDENTIFY: a pessoa aparece na lista do anfitrião com o nome validado.
        await Mandar(ws, "{\"type\":\"IDENTIFY\",\"payload\":{\"name\":\"Ana Beatriz\"}}");
        await Aguardar(ws, "IDENTIFY_ACCEPTED");
        await ServidorTests.Esperar(() => vm.LinhasDosAlunos.Any(l => l.Nome == "Ana Beatriz"));

        // Chat: chega ao anfitrião e conta como não lida.
        await Mandar(ws, "{\"type\":\"CHAT_SEND\",\"payload\":{\"text\":\"Bom dia!\"}}");
        await Aguardar(ws, "CHAT_MESSAGE");
        await ServidorTests.Esperar(() => vm.ChatManager.Messages.Any(m => m.Text == "Bom dia!" && m.Sender == "Ana Beatriz"));

        // Enquete aberta pelo anfitrião: o participante recebe, vota e vê o resultado.
        Assert.Null(vm.AbrirEnquete("Tudo certo?", new[] { "Sim", "Não" }, multipla: false, anonima: false));
        var aberta = await Aguardar(ws, "POLL_OPENED");
        var enquete = aberta.GetProperty("payload");
        var id = enquete.GetProperty("id").GetString();
        var sim = enquete.GetProperty("options")[0].GetProperty("id").GetString();
        await Mandar(ws, $"{{\"type\":\"POLL_VOTE\",\"payload\":{{\"id\":\"{id}\",\"options\":[\"{sim}\"]}}}}");
        var resultado = await Aguardar(ws, "POLL_RESULT");
        Assert.Equal(id, resultado.GetProperty("payload").GetProperty("id").GetString());
        Assert.Single(vm.Enquetes.Atual!.Votos);

        // Rodada de 21 na sala de espera: mesas de dois (a pessoa é o IP, como no Mac:
        // o segundo participante vem de 127.0.0.2); cada um aposta, para na vez dele e recebe o fim.
        using var ws2 = await Conectar("127.0.0.2");
        await Mandar(ws2, "{\"type\":\"IDENTIFY\",\"payload\":{\"name\":\"Bruno Carvalho\"}}");
        await Aguardar(ws2, "IDENTIFY_ACCEPTED");
        vm.DefinirJogoHabilitado(true);
        vm.Jogo.DefinirLugares(2);   // o anfitrião escolhe mesas de dois (o padrão é quatro)
        Assert.True(vm.Jogo.Habilitado);
        await Mandar(ws, "{\"type\":\"GAME_JOIN\"}");
        await Mandar(ws2, "{\"type\":\"GAME_JOIN\"}");
        var rodadas = await Task.WhenAll(JogarUmaRodada(ws), JogarUmaRodada(ws2));
        foreach (var r in rodadas) Assert.Contains("\"desfecho\":", r);
        Assert.Equal(1, vm.Jogo.Resumo.Mesas);

        // Arquivo do participante ao anfitrião: bilhete pelo WebSocket, envio por HTTP, cartão em "Dos participantes".
        var conteudo = Enumerable.Range(0, 200_000).Select(i => (byte)(i % 251)).ToArray();
        await Mandar(ws, $"{{\"type\":\"UPLOAD_REQUEST\",\"payload\":{{\"name\":\"Trabalho.pdf\",\"size\":{conteudo.Length}}}}}");
        var bilhete = (await Aguardar(ws, "UPLOAD_READY")).GetProperty("payload").GetProperty("token").GetString();
        var envio = await http.PostAsync($"http://127.0.0.1:{servidor.Port}/upload/{bilhete}", new ByteArrayContent(conteudo));
        Assert.Equal(HttpStatusCode.OK, envio.StatusCode);
        await ServidorTests.Esperar(() => vm.ArquivosRecebidos.Count == 1);
        Assert.Equal("Ana Beatriz", vm.ArquivosRecebidos[0].De);
        Assert.Equal(conteudo, File.ReadAllBytes(vm.ArquivosRecebidos[0].Caminho));

        // Arquivo do anfitrião aos participantes: aparece na lista e baixa inteiro.
        var apostila = Path.Combine(pasta, "Apostila.pdf");
        File.WriteAllBytes(apostila, Enumerable.Range(0, 7000).Select(i => (byte)(i % 13)).ToArray());
        vm.ShareFiles(new[] { apostila });
        var lista = await Aguardar(ws, "FILES");
        Assert.Contains("Apostila.pdf", lista.GetRawText());
        var baixado = await http.GetByteArrayAsync($"http://127.0.0.1:{servidor.Port}/arquivos/{vm.SharedFiles[0].Id}");
        Assert.Equal(File.ReadAllBytes(apostila), baixado);
        await ServidorTests.Esperar(() => vm.FileDownloadStatsPorArquivo.TryGetValue(vm.SharedFiles[0].Id, out var s) && s.Concluidos == 1);
    }
}
