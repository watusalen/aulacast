using System.Net;
using System.Net.Sockets;
using System.Threading.Channels;

namespace AulaCast.Core;

/// Uma conexão com o navegador (o `NWConnection` do Mac). Os envios saem na ordem em que foram
/// pedidos, um de cada vez, venham de que thread vierem.
public interface IConexao
{
    /// IPv4 do participante, sem `::ffff:` nem zona (`%`).
    string Ip { get; }
    /// Põe os bytes na fila de envio.
    void Enviar(byte[] dados);
    /// Põe na fila e espera sair: `false` se a conexão caiu. Serve ao download, que só lê o
    /// próximo pedaço do disco depois de entregar o anterior.
    Task<bool> EnviarAsync(byte[] dados);
    /// Fecha depois de enviar o que está na fila (o `send` com `cancel` na conclusão do Mac).
    void Encerrar();
    /// Fecha agora, sem esperar a fila (`cancel`).
    void Cancelar();
    /// Lê o que chegou; 0 quando o outro lado fechou. Lança se a conexão falhou.
    Task<int> ReceberAsync(Memory<byte> destino);
}

/// Normaliza o endereço do participante: o socket de duas pilhas entrega `::ffff:192.168.0.5`, e a
/// lista de presença e o limite de votos contam por IP.
public static class EnderecoDoParticipante
{
    public static string De(EndPoint? ponto)
    {
        if (ponto is not IPEndPoint ip) return "desconhecido";
        var a = ip.Address.IsIPv4MappedToIPv6 ? ip.Address.MapToIPv4() : ip.Address;
        var texto = a.ToString();
        int zona = texto.IndexOf('%');
        return zona >= 0 ? texto[..zona] : texto;
    }
}

/// `IConexao` sobre um `Socket` TCP. Um laço só escreve no socket, então envios concorrentes nunca
/// se misturam; o fechamento é um item da mesma fila.
public sealed class ConexaoTcp : IConexao
{
    private readonly Socket socket;
    private readonly Channel<(byte[]? Dados, TaskCompletionSource<bool>? Feito, bool Fechar)> fila =
        Channel.CreateUnbounded<(byte[]?, TaskCompletionSource<bool>?, bool)>(new UnboundedChannelOptions { SingleReader = true });
    private int fechada;

    public string Ip { get; }
    /// Avisado uma vez quando o socket é fechado (por qualquer caminho).
    public event Action? AoFechar;

    public ConexaoTcp(Socket socket)
    {
        this.socket = socket;
        socket.NoDelay = true;
        Ip = EnderecoDoParticipante.De(socket.RemoteEndPoint);
        _ = Task.Run(LacoDeEnvio);
    }

    public void Enviar(byte[] dados)
    {
        if (Volatile.Read(ref fechada) == 0) fila.Writer.TryWrite((dados, null, false));
    }

    public Task<bool> EnviarAsync(byte[] dados)
    {
        if (Volatile.Read(ref fechada) != 0) return Task.FromResult(false);
        var feito = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!fila.Writer.TryWrite((dados, feito, false))) return Task.FromResult(false);
        return feito.Task;
    }

    public void Encerrar() => fila.Writer.TryWrite((null, null, true));

    public void Cancelar() => Fechar(gracioso: false);

    public async Task<int> ReceberAsync(Memory<byte> destino)
    {
        if (Volatile.Read(ref fechada) != 0) return 0;
        try { return await socket.ReceiveAsync(destino, SocketFlags.None).ConfigureAwait(false); }
        catch (ObjectDisposedException) { return 0; }
    }

    private async Task LacoDeEnvio()
    {
        await foreach (var item in fila.Reader.ReadAllAsync().ConfigureAwait(false))
        {
            if (item.Fechar) { Fechar(gracioso: true); break; }
            if (item.Dados is null) continue;
            bool ok;
            try
            {
                int enviado = 0;
                while (enviado < item.Dados.Length)
                    enviado += await socket.SendAsync(item.Dados.AsMemory(enviado), SocketFlags.None).ConfigureAwait(false);
                ok = true;
            }
            catch (Exception) { ok = false; }
            item.Feito?.TrySetResult(ok);
            if (!ok) { Fechar(gracioso: false); break; }
        }
        while (fila.Reader.TryRead(out var resto)) resto.Feito?.TrySetResult(false);
    }

    /// Gracioso: `Shutdown(Send)` antes de fechar, e o que ainda chegar é lido e jogado fora por um
    /// instante. Fechar com bytes por ler manda RST, e o navegador perde a resposta (um 403 ou 413
    /// do envio com o corpo ainda chegando).
    private void Fechar(bool gracioso)
    {
        if (Interlocked.Exchange(ref fechada, 1) != 0) return;
        fila.Writer.TryComplete();
        if (gracioso)
        {
            try { socket.Shutdown(SocketShutdown.Send); } catch { }
            _ = Task.Run(async () =>
            {
                var lixo = new byte[8192];
                using var limite = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                try { while (await socket.ReceiveAsync(lixo, SocketFlags.None, limite.Token).ConfigureAwait(false) > 0) { } }
                catch { }
                socket.Dispose();
                AoFechar?.Invoke();
            });
        }
        else
        {
            try { socket.Dispose(); } catch { }
            AoFechar?.Invoke();
        }
    }
}
