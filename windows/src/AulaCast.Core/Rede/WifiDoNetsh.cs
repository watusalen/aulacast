using System.Globalization;
using System.Text.RegularExpressions;

namespace AulaCast.Core;

/// Wi-Fi do computador para o arquivo da sessão (`SessionSampler` do Mac: rssi, ruido, taxaTxMbps,
/// canal), lido da saída de `netsh wlan show interfaces`. O texto vem no idioma do Windows, então
/// as chaves em inglês e em português valem. O Windows não informa o ruído: fica 0.
public static class WifiDoNetsh
{
    public static Dictionary<string, object?>? Ler(string saida)
    {
        var campos = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var linha in saida.Split('\n'))
        {
            var i = linha.IndexOf(':');
            if (i <= 0) continue;
            var chave = linha[..i].Trim();
            if (!campos.ContainsKey(chave)) campos[chave] = linha[(i + 1)..].Trim();
        }
        string? Valor(params string[] chaves) => chaves.Select(c => campos.GetValueOrDefault(c)).FirstOrDefault(v => v != null);
        static double? Numero(string? s)
        {
            var m = s == null ? null : Regex.Match(s, @"-?\d+([.,]\d+)?");
            return m is { Success: true } ? double.Parse(m.Value.Replace(',', '.'), CultureInfo.InvariantCulture) : null;
        }

        var estado = Valor("State", "Estado");
        if (estado != null && !Regex.IsMatch(estado, "^(connected|conectado)", RegexOptions.IgnoreCase)) return null;
        var rssi = Numero(Valor("Rssi"));
        if (rssi == null && Numero(Valor("Signal", "Sinal")) is { } pct) rssi = Math.Round(pct / 2 - 100);
        var taxa = Numero(Valor("Transmit rate (Mbps)", "Taxa de transmissão (Mbps)", "Taxa de transmissao (Mbps)"));
        if (rssi == null && taxa == null) return null;
        return new Dictionary<string, object?>
        {
            ["rssi"] = (int)(rssi ?? 0),
            ["ruido"] = 0,
            ["taxaTxMbps"] = taxa ?? 0,
            ["canal"] = (int)(Numero(Valor("Channel", "Canal")) ?? 0),
        };
    }
}
