using System.Globalization;
using System.Text;

namespace AulaCast.Core;

/// Pastas de dados em `Documentos\AulaCast` (`PastasDoApp`).
public static class PastasDoApp
{
    public static string Raiz => Path.Combine(
        System.Environment.GetFolderPath(System.Environment.SpecialFolder.MyDocuments) is { Length: > 0 } d ? d : Path.GetTempPath(),
        "AulaCast");
    public static string Metricas => Path.Combine(Raiz, "Metricas");
    public static string Chamadas => Path.Combine(Raiz, "Listas de presença");
    public static string Enquetes => Path.Combine(Raiz, "Enquetes");
    public static string Recebidos => Path.Combine(Raiz, "Recebidos");
}

/// Lista de presença em CSV (RF-21): `;`, UTF-8 com BOM, CRLF, decimais com vírgula.
public static class ChamadaCSV
{
    public static readonly string[] Cabecalho =
        { "Nome", "Presença", "Entrou", "Saiu", "Minutos na transmissão", "Minutos vendo", "Percentual vendo" };

    /// `fuso` converte as horas (guardadas em hora local) para o fuso pedido; nulo mantém a hora local.
    public static byte[] Gerar(IEnumerable<AttendanceSummary> resumos, DateTime fimDaSessao, TimeZoneInfo? fuso = null)
    {
        string Data(DateTime d) => Converter(d, fuso).ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture);
        var ordenados = resumos.Where(r => r.Nome != null)
            .Select(r => (Chave: AttendanceLedger.Normalizar(r.Nome!), r))
            .OrderBy(x => x.Chave, StringComparer.Ordinal).ThenBy(x => x.r.EntrouAs);
        var linhas = new List<string> { string.Join(';', Cabecalho) };
        foreach (var (_, r) in ordenados)
        {
            var saiu = r.Conectada ? fimDaSessao : (r.UltimaSaidaAs ?? fimDaSessao);
            linhas.Add(string.Join(';', Campo(r.Nome!), "Presente", Data(r.EntrouAs), Data(saiu),
                Decimal(r.NaAula / 60), Decimal(r.AVista / 60), Decimal(r.FracaoAVista * 100)));
        }
        var texto = string.Join("\r\n", linhas) + "\r\n";
        return new byte[] { 0xEF, 0xBB, 0xBF }.Concat(Encoding.UTF8.GetBytes(texto)).ToArray();
    }

    internal static DateTime Converter(DateTime d, TimeZoneInfo? fuso) =>
        fuso == null ? d : TimeZoneInfo.ConvertTime(DateTime.SpecifyKind(d, d.Kind == DateTimeKind.Unspecified ? DateTimeKind.Local : d.Kind), fuso);

    /// Uma casa decimal, com vírgula, sem depender do idioma do sistema (`%.1f`).
    public static string Decimal(double valor) =>
        valor.ToString("F1", CultureInfo.InvariantCulture).Replace('.', ',');

    /// O que o Swift chama de `isNewline`: LF, VT, FF, CR, NEL, LS e PS.
    private static readonly char[] QuebraDeLinha = { (char)0x0A, (char)0x0B, (char)0x0C, (char)0x0D, (char)0x85, (char)0x2028, (char)0x2029 };

    /// Neutraliza fórmulas e aplica aspas RFC 4180 se houver `;`, `"` ou quebra de linha.
    public static string Campo(string texto)
    {
        var t = texto;
        if (t.Length > 0 && "=+-@\t\r".Contains(t[0])) t = "'" + t;
        if (!t.Any(c => c == ';' || c == '"' || QuebraDeLinha.Contains(c))) return t;
        return "\"" + t.Replace("\"", "\"\"") + "\"";
    }
}

public abstract record ResultadoDaChamada
{
    public sealed record Salva(string Arquivo, int Alunos) : ResultadoDaChamada;
    public sealed record Vazia : ResultadoDaChamada;
    public sealed record Falhou : ResultadoDaChamada;
}

/// Grava a lista de presença sem sobrescrever (`-2`, `-3`...). Erro de disco vira `Falhou`.
public static class ChamadaWriter
{
    public static ResultadoDaChamada Salvar(IReadOnlyCollection<AttendanceSummary> resumos, DateTime fimDaSessao, string? pasta = null,
        TimeZoneInfo? fuso = null)
    {
        if (resumos.Count == 0) return new ResultadoDaChamada.Vazia();
        var nomeBase = $"lista-de-presenca-{ChamadaCSV.Converter(fimDaSessao, fuso).ToString("yyyy-MM-dd-HHmm", CultureInfo.InvariantCulture)}";
        var url = Gravar(ChamadaCSV.Gerar(resumos, fimDaSessao, fuso), nomeBase, pasta ?? PastasDoApp.Chamadas);
        return url == null ? new ResultadoDaChamada.Falhou() : new ResultadoDaChamada.Salva(url, resumos.Count);
    }

    public static string? Gravar(byte[] dados, string nomeBase, string pasta)
    {
        try
        {
            Directory.CreateDirectory(pasta);
            for (var n = 1; n <= 999; n++)
            {
                var caminho = Path.Combine(pasta, n == 1 ? $"{nomeBase}.csv" : $"{nomeBase}-{n}.csv");
                try
                {
                    using var f = new FileStream(caminho, FileMode.CreateNew, FileAccess.Write);
                    f.Write(dados);
                    return caminho;
                }
                catch (IOException) when (File.Exists(caminho)) { }
            }
        }
        catch { }
        return null;
    }
}
