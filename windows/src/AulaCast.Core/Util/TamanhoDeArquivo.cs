using System.Globalization;

namespace AulaCast.Core;

/// Tamanho de arquivo como o `ByteCountFormatter` do Mac (estilo `.file`, base 1000, pt-BR):
/// "Zero KB", "532 bytes", "48 KB", "1,2 MB", "3,46 GB".
public static class TamanhoDeArquivo
{
    private static readonly CultureInfo Br = CultureInfo.GetCultureInfo("pt-BR");

    public static string Formatar(long bytes)
    {
        if (bytes <= 0) return "Zero KB";
        if (bytes == 1) return "1 byte";
        if (bytes < 1000) return $"{bytes} bytes";
        if (bytes < 1_000_000) return $"{Math.Round(bytes / 1e3, MidpointRounding.AwayFromZero).ToString("0", Br)} KB";
        if (bytes < 1_000_000_000) return $"{(bytes / 1e6).ToString("0.#", Br)} MB";
        return $"{(bytes / 1e9).ToString("0.##", Br)} GB";
    }
}
