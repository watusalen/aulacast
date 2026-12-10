namespace AulaCast.Core;

/// Uma conexão de participante (`ConnectedClient` no Mac).
public sealed record ConnectedClient
{
    public string Id { get; init; } = Guid.NewGuid().ToString().ToUpperInvariant();
    public string Name { get; set; } = "";
    public string IpAddress { get; set; } = "";
    public DateTime ConnectedAt { get; init; } = DateTime.Now;
    /// A aba do participante está visível na tela dele.
    public bool IsWatching { get; set; } = true;
    /// Já disse o nome (passou pelo IDENTIFY).
    public bool HasIdentified { get; set; }
    /// Quando levantou a mão; `null` com a mão abaixada.
    public DateTime? HandRaisedAt { get; set; }
    public bool IsHandRaised => HandRaisedAt != null;

    public ConnectedClient() { }

    public ConnectedClient(string name, string ipAddress, string? id = null, bool hasIdentified = false,
        bool isWatching = true, DateTime? handRaisedAt = null, DateTime? connectedAt = null)
    {
        Id = id ?? Guid.NewGuid().ToString().ToUpperInvariant();
        Name = name;
        IpAddress = ipAddress;
        HasIdentified = hasIdentified;
        IsWatching = isWatching;
        HandRaisedAt = handRaisedAt;
        ConnectedAt = connectedAt ?? DateTime.Now;
    }
}

/// Mensagem do chat (`ChatMessage`). `IsProf` é a mensagem do anfitrião (nome do protocolo).
public sealed record ChatMessage(string Sender, string Text, bool IsProf = false)
{
    public string Id { get; init; } = Guid.NewGuid().ToString().ToUpperInvariant();
    public DateTime Timestamp { get; init; } = DateTime.Now;
}

/// Arquivo que o anfitrião disponibilizou (`SharedFile`). O participante pede pelo `Id`, nunca por caminho.
public sealed record SharedFile(string Name, string Path, long Size)
{
    public string Id { get; init; } = Guid.NewGuid().ToString().ToUpperInvariant();
    public DateTime SharedAt { get; init; } = DateTime.Now;
}

/// Resolução de saída da transmissão (`VideoResolution`).
public enum VideoResolution { P720, P1080 }

public static class VideoResolutionExt
{
    public static string Rotulo(this VideoResolution r) => r == VideoResolution.P720 ? "720p" : "1080p";
    public static int Width(this VideoResolution r) => r == VideoResolution.P720 ? 1280 : 1920;
    public static int Height(this VideoResolution r) => r == VideoResolution.P720 ? 720 : 1080;
    public static VideoResolution? DeRotulo(string s) => s switch { "720p" => VideoResolution.P720, "1080p" => VideoResolution.P1080, _ => null };
}

/// Tipo de fonte de captura (`CaptureSourceType`).
public enum CaptureSourceType { Display, Window }

public static class CaptureSourceTypeExt
{
    public static string Rotulo(this CaptureSourceType t) => t == CaptureSourceType.Display ? "Monitor Completo" : "Janela de Aplicativo";
}

/// Monitor ou janela disponível para captura (`DisplaySource`). No Windows, `Handle` é o HMONITOR ou HWND;
/// `OwnerAppId` é o caminho do executável dono da janela (o equivalente ao bundle identifier do Mac).
public sealed record DisplaySource(string Id, string Name, CaptureSourceType Type, long Handle = 0, string? OwnerAppId = null,
    int Width = 0, int Height = 0);

/// Palpite do navegador e do aparelho a partir do User-Agent (`NavegadorDetectado`).
public static class NavegadorDetectado
{
    private static readonly (string[] Marcas, string Nome)[] Navegadores =
    {
        (new[] { "Edg/", "EdgA/", "EdgiOS/" }, "Edge"), (new[] { "OPR/", "Opera" }, "Opera"),
        (new[] { "FxiOS", "Firefox" }, "Firefox"), (new[] { "CriOS", "Chrome/" }, "Chrome"),
    };
    private static readonly (string Marca, string Nome)[] Aparelhos =
    {
        ("iPhone", "iPhone"), ("iPad", "iPad"), ("Android", "Android"), ("CrOS", "Chromebook"),
        ("Windows", "Windows"), ("Macintosh", "Mac"), ("Linux", "Linux"), ("X11", "Linux"),
    };

    /// "<Navegador> no <Aparelho>"; só o navegador se o aparelho for desconhecido; `null` sem navegador.
    public static string? Descrever(string ua)
    {
        var achado = Navegadores.FirstOrDefault(n => n.Marcas.Any(m => ua.Contains(m, StringComparison.Ordinal))).Nome
            ?? (ua.Contains("Safari/", StringComparison.Ordinal) && ua.Contains("Version/", StringComparison.Ordinal) ? "Safari" : null);
        if (achado == null) return null;
        var aparelho = Aparelhos.FirstOrDefault(a => ua.Contains(a.Marca, StringComparison.Ordinal)).Nome;
        return aparelho == null ? achado : $"{achado} no {aparelho}";
    }
}
