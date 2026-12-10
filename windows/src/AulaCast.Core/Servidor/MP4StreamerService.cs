using System.Diagnostics;
using System.Text;

namespace AulaCast.Core;

/// Vídeo fMP4 (H.264) em `/stream.mp4` (`MP4StreamerService`). Cada conexão tem fila própria e
/// recebe todo fragmento em ordem; quem não acompanha recomeça no próximo quadro-chave.
public sealed class MP4StreamerService
{
    private sealed record Entrada(byte[] Data, bool Media, long Instante);

    private sealed class Conexao
    {
        public required IConexao Ligacao;
        public required string Ip;
        public readonly List<Entrada> Fila = new();
        public int FilaBytes;
        /// Só libera fragmentos depois que o cabeçalho HTTP saiu.
        public bool Enviando = true;
        /// Conexão nova não recebe P-frame como primeiro fragmento.
        public bool AguardandoKeyFrame = true;

        public void Enfileirar(Entrada e) { Fila.Add(e); FilaBytes += e.Data.Length; }

        public Entrada Desenfileirar()
        {
            var e = Fila[0];
            Fila.RemoveAt(0);
            FilaBytes -= e.Data.Length;
            return e;
        }

        /// Descarta a mídia pendente, mas guarda um segmento de inicialização ainda não enviado.
        public void DescartarMidia()
        {
            Fila.RemoveAll(e => e.Media);
            FilaBytes = Fila.Sum(e => e.Data.Length);
        }
    }

    private readonly object trava = new();
    private readonly Dictionary<IConexao, Conexao> conexoes = new(ReferenceEqualityComparer.Instance);
    private byte[]? initSegment;

    /// Fila de cada participante: ~1 MB e ~1 s. Passou, descarta e recomeça no próximo quadro-chave.
    public const int FilaMaxBytes = 1_000_000;
    private static readonly long FilaMaxIdade = Stopwatch.Frequency;
    public const int MaxConexoesPorIP = 4;
    public const int MaxConexoesTotal = 120;
    /// Só pede quadro-chave por participante lento se nenhum saiu nesta janela.
    private static readonly long JanelaSemKeyFrame = 2 * Stopwatch.Frequency;
    private long? ultimoKeyFramePublicado;

    /// Um quadro-chave faz falta (participante novo, ou que perdeu a sincronia). Pedidos agrupados.
    public Action? OnNeedsKeyFrame { get; set; }
    /// Eventos para o arquivo da sessão (`fila`, `quadroChave`).
    public Action<string, Dictionary<string, object?>>? OnEvento { get; set; }

    private readonly double janelaDeKeyFrame;
    private readonly object keyFrameLock = new();
    private long? ultimoPedidoDeKeyFrame;
    private bool pedidoAdiado;
    private int pedidosAtendidos;
    private int estourosDaFila;

    private readonly object contadoresLock = new();
    private readonly StreamSnapshot contadores = new();
    private readonly Dictionary<IConexao, ulong> serieDaConexao = new(ReferenceEqualityComparer.Instance);
    private ulong proximaSerie;

    public MP4StreamerService(double janelaDeKeyFrame = 1.0) { this.janelaDeKeyFrame = janelaDeKeyFrame; }

    public int PedidosDeQuadroChave { get { lock (keyFrameLock) return pedidosAtendidos; } }
    public int EstourosDeFila { get { lock (keyFrameLock) return estourosDaFila; } }
    public int ActiveStreamCount { get { lock (trava) return conexoes.Count; } }

    public StreamSnapshot Snapshot()
    {
        lock (contadoresLock) return MJPEGStreamerService.Copiar(contadores);
    }

    private static double Segundos(long de, long ate) => (ate - de) / (double)Stopwatch.Frequency;

    /// No máximo um pedido por janela; o de dentro da janela é adiado para o fim dela.
    private void PedirKeyFrame(string origem)
    {
        lock (keyFrameLock)
        {
            var agora = Stopwatch.GetTimestamp();
            if (ultimoPedidoDeKeyFrame is { } ultimo)
            {
                var decorrido = Segundos(ultimo, agora);
                if (decorrido < janelaDeKeyFrame)
                {
                    if (!pedidoAdiado)
                    {
                        pedidoAdiado = true;
                        _ = Task.Delay(TimeSpan.FromSeconds(janelaDeKeyFrame - decorrido)).ContinueWith(_ => DispararPedidoAdiado(), TaskScheduler.Default);
                    }
                    return;
                }
            }
            ultimoPedidoDeKeyFrame = agora;
            pedidosAtendidos++;
        }
        OnEvento?.Invoke("quadroChave", new() { ["origem"] = origem });
        OnNeedsKeyFrame?.Invoke();
    }

    private void DispararPedidoAdiado()
    {
        lock (keyFrameLock)
        {
            pedidoAdiado = false;
            ultimoPedidoDeKeyFrame = Stopwatch.GetTimestamp();
            pedidosAtendidos++;
        }
        OnEvento?.Invoke("quadroChave", new() { ["origem"] = "pedido adiado" });
        OnNeedsKeyFrame?.Invoke();
    }

    private void Contar(int bytes, bool fragmentoDeMidia, IConexao c)
    {
        lock (contadoresLock)
        {
            contadores.BytesEnviados += (ulong)bytes;
            if (!serieDaConexao.TryGetValue(c, out var serie)) return;
            contadores.BytesPorAluno[serie] = contadores.BytesPorAluno.GetValueOrDefault(serie) + (ulong)bytes;
            if (fragmentoDeMidia && contadores.QuadrosPorAluno.TryGetValue(serie, out var q)) contadores.QuadrosPorAluno[serie] = q + 1;
        }
    }

    private void ContarEstouro(IConexao c)
    {
        lock (contadoresLock)
            if (serieDaConexao.TryGetValue(c, out var serie))
                contadores.EstourosPorAluno[serie] = contadores.EstourosPorAluno.GetValueOrDefault(serie) + 1;
    }

    private void EsquecerSerie(IConexao c)
    {
        lock (contadoresLock)
        {
            if (!serieDaConexao.Remove(c, out var serie)) return;
            contadores.QuadrosPorAluno.Remove(serie);
            contadores.IpPorAluno.Remove(serie);
            contadores.BytesPorAluno.Remove(serie);
            contadores.EstourosPorAluno.Remove(serie);
        }
    }

    /// Esquece o segmento de inicialização e derruba os participantes (servidor parou).
    public void Reset()
    {
        List<Conexao> existentes;
        lock (trava)
        {
            initSegment = null;
            ultimoKeyFramePublicado = null;
            existentes = conexoes.Values.ToList();
            conexoes.Clear();
        }
        Derrubar(existentes);
    }

    private void Derrubar(IEnumerable<Conexao> estados)
    {
        foreach (var e in estados) { EsquecerSerie(e.Ligacao); e.Ligacao.Cancelar(); }
    }

    public void ServeStream(IConexao conexao)
    {
        var cabecalho = Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\n" +
                                                "Content-Type: video/mp4\r\n" +
                                                "Cache-Control: no-cache, no-store, must-revalidate\r\n" +
                                                "Pragma: no-cache\r\n" +
                                                "Connection: close\r\n\r\n");
        var estado = new Conexao { Ligacao = conexao, Ip = conexao.Ip };
        lock (trava)
        {
            var doMesmoIP = conexoes.Values.Count(c => c.Ip == estado.Ip);
            if (doMesmoIP >= MaxConexoesPorIP || conexoes.Count >= MaxConexoesTotal)
            {
                conexao.Cancelar();
                return;
            }
            if (initSegment is not null) estado.Enfileirar(new Entrada(initSegment, false, Stopwatch.GetTimestamp()));
            conexoes[conexao] = estado;
        }
        lock (contadoresLock)
        {
            proximaSerie++;
            serieDaConexao[conexao] = proximaSerie;
            contadores.QuadrosPorAluno[proximaSerie] = 0;
            contadores.IpPorAluno[proximaSerie] = estado.Ip;
            contadores.BytesPorAluno[proximaSerie] = 0;
        }
        PedirKeyFrame("aluno novo");

        _ = Task.Run(async () =>
        {
            if (!await conexao.EnviarAsync(cabecalho).ConfigureAwait(false)) { Encerrar(conexao); return; }
            Contar(cabecalho.Length, false, conexao);
            lock (trava) estado.Enviando = false;
            await Bombear(conexao).ConfigureAwait(false);
        });
        _ = Task.Run(() => VigiarSaida(conexao));
    }

    private async Task VigiarSaida(IConexao conexao)
    {
        var lixo = new byte[1024];
        try { while (await conexao.ReceberAsync(lixo).ConfigureAwait(false) > 0) { } }
        catch (Exception) { }
        Encerrar(conexao);
    }

    private void Encerrar(IConexao conexao)
    {
        conexao.Cancelar();
        lock (trava) conexoes.Remove(conexao);
        EsquecerSerie(conexao);
    }

    /// Envia a fila da conexão, um item por vez: o próximo só sai depois que o anterior saiu.
    private async Task Bombear(IConexao conexao)
    {
        while (true)
        {
            Conexao? estado;
            Entrada proximo;
            lock (trava)
            {
                if (!conexoes.TryGetValue(conexao, out estado) || estado.Enviando || estado.Fila.Count == 0) return;
                estado.Enviando = true;
                proximo = estado.Desenfileirar();
            }
            if (!await conexao.EnviarAsync(proximo.Data).ConfigureAwait(false)) { Encerrar(conexao); return; }
            Contar(proximo.Data.Length, proximo.Media, conexao);
            lock (trava) estado.Enviando = false;
        }
    }

    public void DidReceiveFragment(byte[] data, bool isInitSegment, bool isKeyFrame)
    {
        if (!isInitSegment) lock (contadoresLock) contadores.QuadrosPublicados++;

        List<Conexao> alvos;
        bool precisaDeKeyFrame = false, keyFrameRecente;
        var agora = Stopwatch.GetTimestamp();
        var eventosDeFila = new List<string>();
        List<Conexao>? paraDerrubar = null;
        lock (trava)
        {
            if (isInitSegment)
            {
                // Mudança de resolução ao vivo: derruba e deixa o player reconectar com o init novo.
                var mudando = initSegment is not null;
                initSegment = data;
                var existentes = conexoes.Values.ToList();
                if (mudando)
                {
                    conexoes.Clear();
                    paraDerrubar = existentes;
                    alvos = new();
                }
                else
                {
                    var entradaInit = new Entrada(data, false, agora);
                    foreach (var e in existentes) e.Enfileirar(entradaInit);
                    alvos = existentes;
                }
                keyFrameRecente = true;
            }
            else
            {
                if (isKeyFrame) ultimoKeyFramePublicado = agora;
                var entrada = new Entrada(data, true, agora);
                alvos = conexoes.Values.ToList();
                foreach (var e in alvos)
                {
                    if (e.AguardandoKeyFrame && !isKeyFrame) continue;
                    if (e.Fila.Count > 0)
                    {
                        var idade = agora - e.Fila[0].Instante;
                        if (e.FilaBytes + data.Length > FilaMaxBytes || idade > FilaMaxIdade)
                        {
                            e.DescartarMidia();
                            lock (keyFrameLock) estourosDaFila++;
                            ContarEstouro(e.Ligacao);
                            eventosDeFila.Add(e.Ip);
                            if (!isKeyFrame) { e.AguardandoKeyFrame = true; precisaDeKeyFrame = true; continue; }
                        }
                    }
                    e.AguardandoKeyFrame = false;
                    e.Enfileirar(entrada);
                }
                keyFrameRecente = ultimoKeyFramePublicado is { } u && agora - u < JanelaSemKeyFrame;
            }
        }
        if (paraDerrubar is not null) { Derrubar(paraDerrubar); return; }
        foreach (var ip in eventosDeFila) OnEvento?.Invoke("fila", new() { ["ip"] = ip });
        if (precisaDeKeyFrame && !keyFrameRecente) PedirKeyFrame("aluno perdeu a fila");
        foreach (var e in alvos) _ = Bombear(e.Ligacao);
    }
}
