using System.Globalization;
using System.Text;

namespace AulaCast.Core;

/// Quantos participantes estão baixando e quantos já baixaram um arquivo.
public sealed record FileDownloadStats(string FileId, int EmAndamento, int Concluidos);

/// Entrega os arquivos compartilhados pelo anfitrião (`FileDownloadService`). Qualquer tipo vai como
/// `application/octet-stream` com `attachment`; o arquivo sai em pedaços e o próximo só é lido depois
/// que o anterior foi entregue.
public sealed class FileDownloadService
{
    public const string PrefixoDaRota = "/arquivos/";
    public const int TamanhoDoPedaco = 256 * 1024;

    private readonly object trava = new();
    private Dictionary<string, SharedFile> arquivos = new();
    private readonly Dictionary<string, int> emAndamento = new();
    private Dictionary<string, HashSet<string>> concluidos = new();

    /// Avisado a cada download que começa ou termina.
    public Action<FileDownloadStats>? OnEstatisticas { get; set; }

    private FileDownloadStats Estatisticas(string id) =>
        new(id, emAndamento.GetValueOrDefault(id), concluidos.GetValueOrDefault(id)?.Count ?? 0);

    private void Comecou(string id)
    {
        FileDownloadStats agora;
        lock (trava) { emAndamento[id] = emAndamento.GetValueOrDefault(id) + 1; agora = Estatisticas(id); }
        OnEstatisticas?.Invoke(agora);
    }

    /// `ip` só quando o arquivo saiu inteiro: download cancelado não conta.
    private void Terminou(string id, string? ip)
    {
        FileDownloadStats agora;
        lock (trava)
        {
            emAndamento[id] = Math.Max(0, (emAndamento.TryGetValue(id, out var n) ? n : 1) - 1);
            if (ip is not null)
            {
                if (!concluidos.TryGetValue(id, out var s)) concluidos[id] = s = new();
                s.Add(ip);
            }
            agora = Estatisticas(id);
        }
        OnEstatisticas?.Invoke(agora);
    }

    /// Troca a lista inteira do que pode ser baixado.
    public void Atualizar(IEnumerable<SharedFile> lista)
    {
        lock (trava)
        {
            arquivos = lista.GroupBy(f => f.Id).ToDictionary(g => g.Key, g => g.First());
            concluidos = concluidos.Where(c => arquivos.ContainsKey(c.Key)).ToDictionary(c => c.Key, c => c.Value);
        }
    }

    private SharedFile? Arquivo(string id)
    {
        lock (trava) return arquivos.GetValueOrDefault(id);
    }

    /// Atende `GET /arquivos/<id>`.
    public async Task Serve(IConexao conexao, string caminho)
    {
        var id = caminho[PrefixoDaRota.Length..];
        FileStream? leitor = null;
        long tamanho = 0;
        var arquivo = Arquivo(id);
        if (arquivo is not null)
        {
            try { leitor = new FileStream(arquivo.Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete); tamanho = leitor.Length; }
            catch (Exception) { leitor = null; }
        }
        if (arquivo is null || leitor is null)
        {
            // Id desconhecido, removido da lista, ou apagado/movido do disco.
            EnviarNaoEncontrado(conexao);
            return;
        }

        // Tamanho lido agora: se o anfitrião salvou de novo, o Content-Length bate com o que sai.
        var cabecalho = "HTTP/1.1 200 OK\r\n"
            + "Content-Type: application/octet-stream\r\n"
            + $"Content-Length: {tamanho}\r\n"
            + $"Content-Disposition: {Disposicao(arquivo.Name)}\r\n"
            + "Cache-Control: no-store\r\n"
            + "X-Content-Type-Options: nosniff\r\n"
            + "Connection: close\r\n\r\n";

        Comecou(arquivo.Id);
        bool inteiro = false;
        await using (leitor)
        {
            if (await conexao.EnviarAsync(Encoding.UTF8.GetBytes(cabecalho)).ConfigureAwait(false))
            {
                var buffer = new byte[TamanhoDoPedaco];
                while (true)
                {
                    int n;
                    try { n = await leitor.ReadAsync(buffer).ConfigureAwait(false); }
                    catch (Exception) { break; }
                    if (n == 0) { inteiro = true; break; }
                    // Participante cancelou ou saiu da rede.
                    if (!await conexao.EnviarAsync(buffer[..n]).ConfigureAwait(false)) break;
                }
            }
        }
        if (inteiro) conexao.Encerrar(); else conexao.Cancelar();
        Terminou(arquivo.Id, inteiro ? conexao.Ip : null);
    }

    /// `attachment` com o nome original (RFC 6266 / RFC 5987) e uma reserva só em ASCII.
    public static string Disposicao(string nome)
    {
        var semAcentos = new StringBuilder();
        foreach (var c in nome.Normalize(NormalizationForm.FormKD))
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) semAcentos.Append(c);
        var reserva = new StringBuilder();
        foreach (var r in semAcentos.ToString().Normalize(NormalizationForm.FormC).EnumerateRunes())
        {
            int v = r.Value;
            reserva.Append(v < 0x20 || v > 0x7E || v == '"' || v == '\\' ? "_" : r.ToString());
        }
        var codificado = new StringBuilder();
        foreach (var b in Encoding.UTF8.GetBytes(nome))
        {
            char c = (char)b;
            if (b < 128 && (char.IsAsciiLetterOrDigit(c) || "!#$&+-.^_`|~".Contains(c))) codificado.Append(c);
            else codificado.Append('%').Append(b.ToString("X2", CultureInfo.InvariantCulture));
        }
        return $"attachment; filename=\"{reserva}\"; filename*=UTF-8''{codificado}";
    }

    private static void EnviarNaoEncontrado(IConexao conexao)
    {
        var corpo = Encoding.UTF8.GetBytes("Arquivo não disponível. O anfitrião pode tê-lo removido.");
        var cab = $"HTTP/1.1 404 Not Found\r\nContent-Type: text/plain; charset=utf-8\r\nContent-Length: {corpo.Length}\r\nConnection: close\r\n\r\n";
        conexao.Enviar(Encoding.UTF8.GetBytes(cab).Concat(corpo).ToArray());
        conexao.Encerrar();
    }
}
