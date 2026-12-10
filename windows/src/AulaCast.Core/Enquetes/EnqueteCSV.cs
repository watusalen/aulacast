using System.Globalization;
using System.Text;

namespace AulaCast.Core;

/// Enquetes em CSV (ADR-011), no formato da lista de presença. Uma linha por opção.
public static class EnqueteCSV
{
    public static readonly string[] Cabecalho = { "Enquete", "Tipo", "Votos anônimos", "Opção", "Votos", "Percentual", "Quem votou" };

    public static byte[] Gerar(IEnumerable<Enquete> enquetes)
    {
        var linhas = new List<string> { string.Join(';', Cabecalho) };
        foreach (var e in enquetes)
        {
            var totais = e.Totais;
            foreach (var o in e.Opcoes)
            {
                var quem = e.Anonima ? "" : string.Join(" / ", e.Votos.Where(kv => kv.Value.Contains(o.Id))
                    .Select(kv => e.Nomes.GetValueOrDefault(kv.Key)).OfType<string>()
                    .OrderBy(AttendanceLedger.Normalizar, StringComparer.Ordinal));
                var votos = totais.GetValueOrDefault(o.Id);
                linhas.Add(string.Join(';', ChamadaCSV.Campo(e.Pergunta), e.Tipo, e.Anonima ? "Sim" : "Não", ChamadaCSV.Campo(o.Texto),
                    votos.ToString(CultureInfo.InvariantCulture), $"{e.Percentual(votos)}%", ChamadaCSV.Campo(quem)));
            }
        }
        return new byte[] { 0xEF, 0xBB, 0xBF }.Concat(Encoding.UTF8.GetBytes(string.Join("\r\n", linhas) + "\r\n")).ToArray();
    }
}

public abstract record ResultadoDasEnquetes
{
    public sealed record Salvas(string Arquivo, int Enquetes) : ResultadoDasEnquetes;
    public sealed record Vazia : ResultadoDasEnquetes;
    public sealed record Falhou : ResultadoDasEnquetes;
}

public static class EnqueteWriter
{
    public static ResultadoDasEnquetes Salvar(IReadOnlyCollection<Enquete> enquetes, DateTime fimDaSessao, string? pasta = null, TimeZoneInfo? fuso = null)
    {
        if (enquetes.Count == 0) return new ResultadoDasEnquetes.Vazia();
        var nome = $"enquetes-{ChamadaCSV.Converter(fimDaSessao, fuso).ToString("yyyy-MM-dd-HHmm", CultureInfo.InvariantCulture)}";
        var url = ChamadaWriter.Gravar(EnqueteCSV.Gerar(enquetes), nome, pasta ?? PastasDoApp.Enquetes);
        return url == null ? new ResultadoDasEnquetes.Falhou() : new ResultadoDasEnquetes.Salvas(url, enquetes.Count);
    }
}
