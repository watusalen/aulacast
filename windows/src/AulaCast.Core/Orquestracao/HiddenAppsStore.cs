using System.Text.Json;
using System.Text.Json.Serialization;

namespace AulaCast.Core;

/// App que o anfitrião marcou para nunca aparecer na transmissão da tela inteira (`HiddenApp`).
/// No Windows, `BundleID` guarda o caminho do executável (o que identifica o app entre execuções);
/// o nome fica guardado para listar o app mesmo quando ele não está aberto.
public sealed record HiddenApp(
    [property: JsonPropertyName("bundleID")] string BundleID,
    [property: JsonPropertyName("nome")] string Nome);

/// Guarda, entre execuções, os apps ocultos da transmissão (`HiddenAppsStore`). O Mac usa o
/// UserDefaults; aqui é um JSON com o mesmo formato, em `%LOCALAPPDATA%\AulaCast`.
public sealed class HiddenAppsStore
{
    public static string CaminhoPadrao => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AulaCast", "apps-ocultos.json");

    private readonly string caminho;

    public HiddenAppsStore(string? caminho = null) { this.caminho = caminho ?? CaminhoPadrao; }

    /// Dado ausente ou corrompido vira lista vazia: nunca derruba o app.
    public List<HiddenApp> Carregar()
    {
        try
        {
            var apps = JsonSerializer.Deserialize<List<HiddenApp>>(File.ReadAllBytes(caminho));
            return apps == null ? new() : Ordenados(apps.Where(a => a?.BundleID != null && a.Nome != null));
        }
        catch { return new(); }
    }

    public void Salvar(IEnumerable<HiddenApp> apps)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(caminho)!);
            File.WriteAllBytes(caminho, JsonSerializer.SerializeToUtf8Bytes(Ordenados(apps)));
        }
        catch { /* preferência perdida não derruba a transmissão */ }
    }

    /// Ordem estável: por nome (sem diferenciar maiúsculas) e, no empate, pelo id.
    public static List<HiddenApp> Ordenados(IEnumerable<HiddenApp> apps) => apps
        .OrderBy(a => a.Nome, StringComparer.OrdinalIgnoreCase)
        .ThenBy(a => a.BundleID, StringComparer.Ordinal)
        .ToList();
}
