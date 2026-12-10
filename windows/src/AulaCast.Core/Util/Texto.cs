using System.Globalization;

namespace AulaCast.Core;

/// Regras de texto que precisam bater com o Swift (docs/04, seção 3.19).
public static class Texto
{
    /// Quantos caracteres a pessoa vê (grafemas), como `String.count` do Swift.
    /// `string.Length` conta unidades UTF-16 e erra com emoji e acentos combinados.
    public static int Comprimento(string s) => new StringInfo(s).LengthInTextElements;

    /// Os primeiros `n` grafemas, como `String.prefix(n)` do Swift.
    public static string Prefixo(string s, int n)
    {
        if (n <= 0) return "";
        var info = new StringInfo(s);
        return info.LengthInTextElements <= n ? s : info.SubstringByTextElements(0, n);
    }

    /// Os últimos `n` grafemas, como `String.suffix(n)`.
    public static string Sufixo(string s, int n)
    {
        var info = new StringInfo(s);
        var total = info.LengthInTextElements;
        return total <= n ? s : info.SubstringByTextElements(total - n, n);
    }

    /// `trimmingCharacters(in: .whitespacesAndNewlines)`.
    public static string Aparar(string s) => s.Trim();
}
