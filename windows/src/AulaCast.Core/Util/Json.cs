using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Unicode;

namespace AulaCast.Core;

/// JSON como o `JSONSerialization` do Mac: acentos e emoji sem escape, `/` sem escape.
/// Os objetos do protocolo são `Dictionary<string, object?>`, listas e valores simples.
public static class Json
{
    public static readonly JsonSerializerOptions Opcoes = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        WriteIndented = false,
        NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.Strict,
    };

    public static string Texto(object? valor) => JsonSerializer.Serialize(Normalizar(valor), Opcoes);
    public static byte[] Bytes(object? valor) => JsonSerializer.SerializeToUtf8Bytes(Normalizar(valor), Opcoes);

    /// Troca double não finito por null (o Swift recusaria o objeto; aqui nunca derruba).
    private static object? Normalizar(object? v) => v switch
    {
        double d when !double.IsFinite(d) => null,
        float f when !float.IsFinite(f) => null,
        string s => s,
        System.Collections.IDictionary d => d.Keys.Cast<object>().ToDictionary(k => k.ToString()!, k => Normalizar(d[k])),
        System.Collections.IEnumerable e => e.Cast<object?>().Select(Normalizar).ToList(),
        _ => v,
    };
}
