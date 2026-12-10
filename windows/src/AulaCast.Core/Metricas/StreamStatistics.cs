namespace AulaCast.Core;

/// Fotografia dos contadores do envio de vídeo (`StreamSnapshot`). Contadores só crescem.
public sealed class StreamSnapshot
{
    public ulong QuadrosPublicados { get; set; }
    public ulong BytesEnviados { get; set; }
    /// Chave: número de série do vídeo de cada participante (nunca reaproveitado).
    public Dictionary<ulong, ulong> QuadrosPorAluno { get; set; } = new();
    public Dictionary<ulong, string> IpPorAluno { get; set; } = new();
    public Dictionary<ulong, ulong> BytesPorAluno { get; set; } = new();
    public Dictionary<ulong, ulong> EstourosPorAluno { get; set; } = new();
}

/// Taxas entre duas fotografias (`StreamRates`).
public sealed record StreamRates(int Alunos, double FpsDaTela, double FpsMedioPorAluno, double FpsMinimoPorAluno, double MegabitsPorSegundo)
{
    public static StreamRates? Entre(StreamSnapshot antes, StreamSnapshot depois, double segundos)
    {
        if (!(segundos > 0)) return null;
        double soma = 0, minimo = double.PositiveInfinity;
        var alunos = 0;
        foreach (var (aluno, qd) in depois.QuadrosPorAluno)
        {
            if (!antes.QuadrosPorAluno.TryGetValue(aluno, out var qa) || qd < qa) continue;
            var fps = (qd - qa) / segundos;
            soma += fps;
            minimo = Math.Min(minimo, fps);
            alunos++;
        }
        return new StreamRates(alunos, Crescimento(antes.QuadrosPublicados, depois.QuadrosPublicados) / segundos,
            alunos > 0 ? soma / alunos : 0, alunos > 0 ? minimo : 0,
            Crescimento(antes.BytesEnviados, depois.BytesEnviados) * 8.0 / 1_000_000 / segundos);
    }

    /// Contador que recuou (reinício) conta como zero.
    private static ulong Crescimento(ulong antes, ulong depois) => depois >= antes ? depois - antes : 0;
}

public sealed record MedidaDeConexao(string Ip, double Fps, double Mbps, int Quadros, int Estouros);
public sealed record MedidaDoServidor(double Fps, double Mbps, int Quadros, int Estouros, bool Compartilhado);

/// Liga as conexões de vídeo aos participantes pelo IP (`StreamAttribution`).
public static class StreamAttribution
{
    public static List<MedidaDeConexao> Medidas(StreamSnapshot antes, StreamSnapshot depois, double segundos)
    {
        if (!(segundos > 0)) return new();
        var saida = new List<MedidaDeConexao>();
        foreach (var (serie, qd) in depois.QuadrosPorAluno)
        {
            if (!antes.QuadrosPorAluno.TryGetValue(serie, out var qa) || qd < qa || !depois.IpPorAluno.TryGetValue(serie, out var ip)) continue;
            var dq = (int)(qd - qa);
            var bytes = unchecked(depois.BytesPorAluno.GetValueOrDefault(serie) - antes.BytesPorAluno.GetValueOrDefault(serie));
            var est = unchecked(depois.EstourosPorAluno.GetValueOrDefault(serie) - antes.EstourosPorAluno.GetValueOrDefault(serie));
            saida.Add(new MedidaDeConexao(ip, dq / segundos, bytes * 8.0 / 1_000_000 / segundos, dq, unchecked((int)est)));
        }
        return saida;
    }

    /// Por IP: mbps, quadros e estouros somam; fps é o maior. Quem não tem vídeo não aparece.
    public static Dictionary<string, MedidaDoServidor> Atribuir(IReadOnlyDictionary<string, string> alunos, IEnumerable<MedidaDeConexao> conexoes)
    {
        var porIP = new Dictionary<string, MedidaDeConexao>();
        foreach (var c in conexoes)
            porIP[c.Ip] = porIP.TryGetValue(c.Ip, out var a)
                ? new MedidaDeConexao(c.Ip, Math.Max(a.Fps, c.Fps), a.Mbps + c.Mbps, a.Quadros + c.Quadros, a.Estouros + c.Estouros)
                : c;
        var alunosPorIP = alunos.Values.GroupBy(ip => ip).ToDictionary(g => g.Key, g => g.Count());
        var saida = new Dictionary<string, MedidaDoServidor>();
        foreach (var (id, ip) in alunos)
            if (porIP.TryGetValue(ip, out var m))
                saida[id] = new MedidaDoServidor(m.Fps, m.Mbps, m.Quadros, m.Estouros, alunosPorIP[ip] > 1);
        return saida;
    }
}

/// O console de métricas no navegador do participante só existe no build de depuração (ADR-006).
public static class MetricasDebug
{
#if DEBUG || METRICAS_DEBUG
    public static readonly bool ConsoleAtivo = true;
#else
    public static readonly bool ConsoleAtivo = false;
#endif
}
