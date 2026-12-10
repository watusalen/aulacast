using System.Text;

namespace AulaCast.Core;

/// Vídeo MJPEG em `multipart/x-mixed-replace` (`MJPEGStreamerService`), a reserva do H.264, e os
/// contadores do que ele envia.
public sealed class MJPEGStreamerService
{
    private readonly object frameLock = new();
    private byte[]? latestFrameData;
    private ulong frameSequence;
    /// Conexões paradas esperando o próximo quadro; quem publica as acorda na hora.
    private readonly List<TaskCompletionSource> esperandoQuadro = new();

    private readonly object contadoresLock = new();
    private readonly StreamSnapshot contadores = new();
    private readonly Dictionary<IConexao, ulong> serieDaConexao = new(ReferenceEqualityComparer.Instance);
    private ulong proximaSerie;
    private int streamsAtivos;

    /// Quanto esperar por um quadro novo antes de repetir o último, uma vez. O WebKit só desenha uma
    /// parte do multipart quando a próxima começa a chegar (bug 36536).
    public const double AtrasoDaConfirmacao = 0.15;

    /// Quantos participantes estão com o vídeo aberto agora.
    public int ActiveStreamCount => Volatile.Read(ref streamsAtivos);

    public StreamSnapshot Snapshot()
    {
        lock (contadoresLock) return Copiar(contadores);
    }

    internal static StreamSnapshot Copiar(StreamSnapshot s) => new()
    {
        QuadrosPublicados = s.QuadrosPublicados,
        BytesEnviados = s.BytesEnviados,
        QuadrosPorAluno = new(s.QuadrosPorAluno),
        IpPorAluno = new(s.IpPorAluno),
        BytesPorAluno = new(s.BytesPorAluno),
        EstourosPorAluno = new(s.EstourosPorAluno),
    };

    public void UpdateFrame(byte[] data)
    {
        lock (contadoresLock) contadores.QuadrosPublicados++;
        List<TaskCompletionSource> acordar;
        lock (frameLock)
        {
            latestFrameData = data;
            frameSequence++;
            acordar = new(esperandoQuadro);
            esperandoQuadro.Clear();
        }
        foreach (var a in acordar) a.TrySetResult();
    }

    /// Esquece o último quadro: a próxima sessão não abre mostrando a tela da anterior.
    public void Reset()
    {
        lock (frameLock) latestFrameData = null;
    }

    public void ServeStream(IConexao conexao)
    {
        Interlocked.Increment(ref streamsAtivos);
        lock (contadoresLock)
        {
            proximaSerie++;
            serieDaConexao[conexao] = proximaSerie;
            contadores.QuadrosPorAluno[proximaSerie] = 0;
            contadores.IpPorAluno[proximaSerie] = conexao.Ip;
            contadores.BytesPorAluno[proximaSerie] = 0;
        }
        var saida = new Saida();
        _ = Task.Run(() => VigiarSaida(conexao, saida));
        _ = Task.Run(() => Laco(conexao, saida));
    }

    private sealed class Saida { public volatile bool Saiu; }

    /// O navegador não manda nada depois do GET: qualquer fim de leitura é a saída dele.
    private static async Task VigiarSaida(IConexao conexao, Saida saida)
    {
        var lixo = new byte[1024];
        try { while (await conexao.ReceberAsync(lixo).ConfigureAwait(false) > 0) { } }
        catch (Exception) { }
        saida.Saiu = true;
        conexao.Cancelar();
    }

    private void Encerrar(IConexao conexao)
    {
        conexao.Cancelar();
        lock (contadoresLock)
        {
            if (!serieDaConexao.Remove(conexao, out var serie)) return;
            contadores.QuadrosPorAluno.Remove(serie);
            contadores.IpPorAluno.Remove(serie);
            contadores.BytesPorAluno.Remove(serie);
        }
        int atual;
        do { atual = streamsAtivos; } while (atual > 0 && Interlocked.CompareExchange(ref streamsAtivos, atual - 1, atual) != atual);
    }

    private async Task Laco(IConexao conexao, Saida saida)
    {
        const string cab = "HTTP/1.1 200 OK\r\n" +
                           "Content-Type: multipart/x-mixed-replace; boundary=frame\r\n" +
                           "Cache-Control: no-cache, no-store, must-revalidate\r\n" +
                           "Pragma: no-cache\r\n" +
                           "Connection: close\r\n\r\n";
        if (!await conexao.EnviarAsync(Encoding.ASCII.GetBytes(cab)).ConfigureAwait(false)) { Encerrar(conexao); return; }

        ulong ultima = 0;
        bool confirmar = false;
        while (true)
        {
            byte[]? jpeg;
            ulong seq;
            TaskCompletionSource? espera = null;
            lock (frameLock)
            {
                jpeg = latestFrameData;
                seq = frameSequence;
                if (jpeg is null || seq == ultima)
                {
                    espera = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                    esperandoQuadro.Add(espera);
                }
            }

            if (espera is not null)
            {
                // Tela parada: nada sai, então é aqui que se nota a saída do participante.
                if (saida.Saiu) { lock (frameLock) esperandoQuadro.Remove(espera); Encerrar(conexao); return; }
                var paraConfirmar = confirmar && seq == ultima ? jpeg : null;
                var prazo = Task.Delay(TimeSpan.FromSeconds(paraConfirmar is not null ? AtrasoDaConfirmacao : 0.5));
                var venceu = await Task.WhenAny(espera.Task, prazo).ConfigureAwait(false);
                lock (frameLock) esperandoQuadro.Remove(espera);
                if (venceu == prazo && paraConfirmar is not null)
                {
                    if (!await Enviar(paraConfirmar, conexao, quadroNovo: false).ConfigureAwait(false)) { Encerrar(conexao); return; }
                    confirmar = false;
                }
                continue;
            }

            // O próximo quadro só sai quando este terminou de sair (backpressure).
            if (!await Enviar(jpeg!, conexao, quadroNovo: true).ConfigureAwait(false)) { Encerrar(conexao); return; }
            ultima = seq;
            confirmar = true;
        }
    }

    private async Task<bool> Enviar(byte[] jpeg, IConexao conexao, bool quadroNovo)
    {
        var cab = Encoding.ASCII.GetBytes($"--frame\r\nContent-Type: image/jpeg\r\nContent-Length: {jpeg.Length}\r\n\r\n");
        var pacote = new byte[cab.Length + jpeg.Length + 2];
        cab.CopyTo(pacote, 0);
        jpeg.CopyTo(pacote, cab.Length);
        pacote[^2] = (byte)'\r';
        pacote[^1] = (byte)'\n';
        if (!await conexao.EnviarAsync(pacote).ConfigureAwait(false)) return false;
        lock (contadoresLock)
        {
            contadores.BytesEnviados += (ulong)pacote.Length;
            if (serieDaConexao.TryGetValue(conexao, out var serie))
            {
                contadores.BytesPorAluno[serie] = contadores.BytesPorAluno.GetValueOrDefault(serie) + (ulong)pacote.Length;
                if (quadroNovo && contadores.QuadrosPorAluno.TryGetValue(serie, out var q)) contadores.QuadrosPorAluno[serie] = q + 1;
            }
        }
        return true;
    }
}
