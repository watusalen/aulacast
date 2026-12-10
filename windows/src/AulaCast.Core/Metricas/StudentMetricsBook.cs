using System.Globalization;
using System.Text;
using System.Text.Json;

namespace AulaCast.Core;

/// Rede informada pelo navegador (`navigator.connection`).
public sealed record StudentConnectionInfo(string? Tipo = null, double? DownlinkMbps = null, int? RttMs = null);

/// O que o navegador mede do próprio vídeo (`METRICS`). Números nulos na rota MJPEG.
public sealed record StudentMetricsReport(string Rota, double? Fps, double? Mbps, int? Dropped, int? LagMs,
    long? DroppedTotal = null, int? RttMs = null, double? BufferS = null, double? PlaybackRate = null, bool? Visivel = null,
    StudentConnectionInfo? Conexao = null);

/// O que o navegador diz de si uma vez só (`ENV`).
public sealed record StudentEnvironment(string? UserAgent, string? Plataforma, int? TelaLarg, int? TelaAlt, double? Dpr, string? Idioma,
    StudentConnectionInfo? Conexao);

/// Última medição de cada participante, com validação estrita e limite de 1 mensagem por segundo (`StudentMetricsBook`).
public sealed class StudentMetricsBook
{
    public static readonly HashSet<string> RotasValidas = new() { "H.264", "MJPEG" };
    public const int MaxLinhas = 100;
    private static readonly HashSet<string> ChavesConhecidas = new()
        { "rota", "fps", "mbps", "dropped", "lagMs", "droppedTotal", "rttMs", "bufferS", "playbackRate", "visivel", "conexao" };
    private static readonly HashSet<string> ChavesDoAmbiente = new() { "userAgent", "plataforma", "telaLarg", "telaAlt", "dpr", "idioma", "conexao" };
    private static readonly HashSet<string> ChavesDaConexao = new() { "tipo", "downlinkMbps", "rttMs" };
    private const double IntervaloMinimo = 1;
    public static readonly HashSet<string> EventosValidos = new() { "rota", "video_reconexao", "quota", "seek", "ws_reconexao" };
    public const int MaxEventosPorSegundo = 5;
    private const int MaxChavesDoEvento = 6, MaxTextoDoEvento = 80;

    private readonly Func<DateTime> agora;
    private readonly object trava = new();
    private readonly Dictionary<string, StudentMetricsReport> ultimas = new();
    private readonly Dictionary<string, DateTime> aceitoEm = new();
    private readonly Dictionary<string, StudentEnvironment> ambientes = new();
    private readonly Dictionary<string, (DateTime Inicio, int Quantos)> janelaDeEventos = new();

    public StudentMetricsBook(Func<DateTime>? agora = null) { this.agora = agora ?? (() => DateTime.Now); }

    public bool Registrar(string clientId, JsonElement? payload)
    {
        if (Validar(payload) is not { } relatorio) return false;
        var t = agora();
        lock (trava)
        {
            if (aceitoEm.TryGetValue(clientId, out var anterior) && (t - anterior).TotalSeconds < IntervaloMinimo) return false;
            aceitoEm[clientId] = t;
            ultimas[clientId] = relatorio;
            return true;
        }
    }

    public StudentEnvironment? RegistrarAmbiente(string clientId, JsonElement? payload)
    {
        if (ValidarAmbiente(payload) is not { } amb) return null;
        lock (trava)
        {
            if (ambientes.ContainsKey(clientId)) return null;
            ambientes[clientId] = amb;
            return amb;
        }
    }

    public StudentEnvironment? Ambiente(string clientId) { lock (trava) return ambientes.GetValueOrDefault(clientId); }

    public (string Tipo, Dictionary<string, object> Dados)? RegistrarEvento(string clientId, JsonElement? payload)
    {
        if (ValidarEvento(payload) is not { } evento) return null;
        var t = agora();
        lock (trava)
        {
            var janela = janelaDeEventos.TryGetValue(clientId, out var j) ? j : (t, 0);
            if ((t - janela.Item1).TotalSeconds >= 1) janela = (t, 0);
            if (janela.Item2 >= MaxEventosPorSegundo) return null;
            janelaDeEventos[clientId] = (janela.Item1, janela.Item2 + 1);
            return evento;
        }
    }

    public void Remover(string clientId)
    {
        lock (trava) { ultimas.Remove(clientId); aceitoEm.Remove(clientId); ambientes.Remove(clientId); janelaDeEventos.Remove(clientId); }
    }

    public void RemoverTudo()
    {
        lock (trava) { ultimas.Clear(); aceitoEm.Clear(); ambientes.Clear(); janelaDeEventos.Clear(); }
    }

    public StudentMetricsReport? Relatorio(string clientId) { lock (trava) return ultimas.GetValueOrDefault(clientId); }

    public Dictionary<string, (StudentMetricsReport Relatorio, double ReportadoHa)> Relatorios(IReadOnlyDictionary<string, string> nomes)
    {
        Dictionary<string, StudentMetricsReport> copia; Dictionary<string, DateTime> desde;
        lock (trava) { copia = new(ultimas); desde = new(aceitoEm); }
        var t = agora();
        return copia.Where(kv => nomes.ContainsKey(kv.Key))
            .ToDictionary(kv => kv.Key, kv => (kv.Value, (t - desde.GetValueOrDefault(kv.Key, t)).TotalSeconds));
    }

    /// Linhas da tabela, por nome, no máximo `MaxLinhas`.
    public List<Dictionary<string, object?>> Linhas(IReadOnlyDictionary<string, string> nomes)
    {
        Dictionary<string, StudentMetricsReport> copia; Dictionary<string, DateTime> desde;
        lock (trava) { copia = new(ultimas); desde = new(aceitoEm); }
        var t = agora();
        return copia.Where(kv => nomes.ContainsKey(kv.Key)).Select(kv => (Nome: nomes[kv.Key], Id: kv.Key, R: kv.Value))
            .OrderBy(x => x.Nome, StringComparer.Ordinal).Take(MaxLinhas)
            .Select(x => new Dictionary<string, object?>
            {
                ["nome"] = x.Nome, ["rota"] = x.R.Rota, ["fps"] = x.R.Fps, ["mbps"] = x.R.Mbps, ["dropped"] = x.R.Dropped,
                ["lagMs"] = x.R.LagMs, ["reportadoHa"] = (t - desde.GetValueOrDefault(x.Id, t)).TotalSeconds,
            }).ToList();
    }

    // MARK: Validação. "Ausente ou null" vale sem medição; tipo errado invalida a mensagem inteira.

    private readonly struct Talvez<T>
    {
        public readonly bool Ok; public readonly T? Valor;
        public Talvez(T? v) { Ok = true; Valor = v; }
        public static readonly Talvez<T> Invalido = default;
    }

    private static bool Objeto(JsonElement? p, HashSet<string> chaves, out JsonElement o)
    {
        o = default;
        if (p is not { ValueKind: JsonValueKind.Object } x) return false;
        foreach (var prop in x.EnumerateObject()) if (!chaves.Contains(prop.Name)) return false;
        o = x;
        return true;
    }

    private static JsonElement? Campo(JsonElement o, string nome) => o.TryGetProperty(nome, out var v) ? v : null;
    private static bool Ausente(JsonElement? v) => v is null || v.Value.ValueKind == JsonValueKind.Null;

    private static Talvez<double?> Numero(JsonElement? bruto, double min, double max)
    {
        if (Ausente(bruto)) return new(null);
        var v = bruto!.Value;
        double n;
        if (v.ValueKind == JsonValueKind.String)
        {
            if (!double.TryParse(v.GetString(), NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint | NumberStyles.AllowExponent,
                    CultureInfo.InvariantCulture, out n)) return Talvez<double?>.Invalido;
        }
        else if (v.ValueKind == JsonValueKind.Number) { if (!v.TryGetDouble(out n)) return Talvez<double?>.Invalido; }
        else return Talvez<double?>.Invalido;
        if (!double.IsFinite(n)) return Talvez<double?>.Invalido;
        return new(Math.Min(Math.Max(n, min), max));
    }

    private static Talvez<bool?> Booleano(JsonElement? bruto)
    {
        if (Ausente(bruto)) return new(null);
        return bruto!.Value.ValueKind switch
        {
            JsonValueKind.True => new(true),
            JsonValueKind.False => new(false),
            _ => Talvez<bool?>.Invalido,
        };
    }

    /// Texto sem caractere de controle, formatação nem separador de linha/parágrafo, cortado em `max` grafemas.
    private static Talvez<string?> TextoLimpo(JsonElement? bruto, int max)
    {
        if (Ausente(bruto)) return new(null);
        if (bruto!.Value.ValueKind != JsonValueKind.String) return Talvez<string?>.Invalido;
        return TextoLimpo(bruto.Value.GetString()!, max);
    }

    private static Talvez<string?> TextoLimpo(string s, int max)
    {
        foreach (var r in s.EnumerateRunes())
        {
            var c = Rune.GetUnicodeCategory(r);
            if (c is UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator)
                return Talvez<string?>.Invalido;
        }
        return new(Texto.Prefixo(s, max));
    }

    private static Talvez<StudentConnectionInfo?> Conexao(JsonElement? bruto)
    {
        if (Ausente(bruto)) return new(null);
        if (!Objeto(bruto, ChavesDaConexao, out var d)) return Talvez<StudentConnectionInfo?>.Invalido;
        var tipo = TextoLimpo(Campo(d, "tipo"), 16);
        var down = Numero(Campo(d, "downlinkMbps"), 0, 100_000);
        var rtt = Numero(Campo(d, "rttMs"), 0, 3_600_000);
        if (!tipo.Ok || !down.Ok || !rtt.Ok) return Talvez<StudentConnectionInfo?>.Invalido;
        return new(new StudentConnectionInfo(tipo.Valor, down.Valor, (int?)rtt.Valor));
    }

    public static StudentMetricsReport? Validar(JsonElement? payload)
    {
        if (!Objeto(payload, ChavesConhecidas, out var p)) return null;
        if (Campo(p, "rota") is not { ValueKind: JsonValueKind.String } r || !RotasValidas.Contains(r.GetString()!)) return null;
        var fps = Numero(Campo(p, "fps"), 0, 240);
        var mbps = Numero(Campo(p, "mbps"), 0, 1000);
        var dropped = Numero(Campo(p, "dropped"), 0, 1e9);
        var lag = Numero(Campo(p, "lagMs"), 0, 3_600_000);
        var total = Numero(Campo(p, "droppedTotal"), 0, 1e12);
        var rtt = Numero(Campo(p, "rttMs"), 0, 3_600_000);
        var buffer = Numero(Campo(p, "bufferS"), 0, 3600);
        var taxa = Numero(Campo(p, "playbackRate"), 0, 16);
        var visivel = Booleano(Campo(p, "visivel"));
        var conexao = Conexao(Campo(p, "conexao"));
        if (!(fps.Ok && mbps.Ok && dropped.Ok && lag.Ok && total.Ok && rtt.Ok && buffer.Ok && taxa.Ok && visivel.Ok && conexao.Ok)) return null;
        return new StudentMetricsReport(r.GetString()!, fps.Valor, mbps.Valor, (int?)dropped.Valor, (int?)lag.Valor, (long?)total.Valor,
            (int?)rtt.Valor, buffer.Valor, taxa.Valor, visivel.Valor, conexao.Valor);
    }

    public static StudentEnvironment? ValidarAmbiente(JsonElement? payload)
    {
        if (!Objeto(payload, ChavesDoAmbiente, out var p)) return null;
        var ua = TextoLimpo(Campo(p, "userAgent"), 200);
        var plat = TextoLimpo(Campo(p, "plataforma"), 40);
        var larg = Numero(Campo(p, "telaLarg"), 0, 20_000);
        var alt = Numero(Campo(p, "telaAlt"), 0, 20_000);
        var dpr = Numero(Campo(p, "dpr"), 0, 16);
        var idioma = TextoLimpo(Campo(p, "idioma"), 16);
        var conexao = Conexao(Campo(p, "conexao"));
        if (!(ua.Ok && plat.Ok && larg.Ok && alt.Ok && dpr.Ok && idioma.Ok && conexao.Ok)) return null;
        return new StudentEnvironment(ua.Valor, plat.Valor, (int?)larg.Valor, (int?)alt.Valor, dpr.Valor, idioma.Valor, conexao.Valor);
    }

    /// `{tipo, dados}`: tipo na lista; `dados` plano com até 6 chaves curtas, valores texto, número finito ou booleano.
    public static (string Tipo, Dictionary<string, object> Dados)? ValidarEvento(JsonElement? payload)
    {
        if (!Objeto(payload, new HashSet<string> { "tipo", "dados" }, out var p)) return null;
        if (Campo(p, "tipo") is not { ValueKind: JsonValueKind.String } t || !EventosValidos.Contains(t.GetString()!)) return null;
        var tipo = t.GetString()!;
        var bruto = Campo(p, "dados");
        if (Ausente(bruto)) return (tipo, new());
        if (bruto!.Value.ValueKind != JsonValueKind.Object) return null;
        var props = bruto.Value.EnumerateObject().ToList();
        if (props.Count > MaxChavesDoEvento) return null;
        var limpos = new Dictionary<string, object>();
        foreach (var prop in props)
        {
            var chave = prop.Name;
            if (chave.Length == 0 || chave.Length > 24 || !chave.All(c => c < 128 && (char.IsLetterOrDigit(c) || c == '_'))) return null;
            switch (prop.Value.ValueKind)
            {
                case JsonValueKind.True: limpos[chave] = true; break;
                case JsonValueKind.False: limpos[chave] = false; break;
                case JsonValueKind.Number:
                    if (!prop.Value.TryGetDouble(out var n) || !double.IsFinite(n)) return null;
                    limpos[chave] = n;
                    break;
                case JsonValueKind.String:
                    var s = TextoLimpo(prop.Value.GetString()!, MaxTextoDoEvento);
                    if (!s.Ok || s.Valor == null) return null;
                    limpos[chave] = s.Valor;
                    break;
                default: return null;
            }
        }
        return (tipo, limpos);
    }
}
