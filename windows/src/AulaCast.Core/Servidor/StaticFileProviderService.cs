using System.Text;

namespace AulaCast.Core;

/// Leitura e entrega segura da página do participante (`StaticFileProviderService`).
public sealed class StaticFileProviderService
{
    private readonly string webAssetsPath;

    public StaticFileProviderService(string webAssetsPath)
    {
        this.webAssetsPath = Path.GetFullPath(webAssetsPath);
    }

    public void Serve(IConexao conexao, string request)
    {
        var (status, tipo, corpo) = Responder(request);
        Enviar(conexao, status, tipo, corpo);
    }

    /// A resposta para a requisição, sem rede (status, Content-Type, corpo).
    public (int Status, string? ContentType, byte[] Corpo) Responder(string request)
    {
        var pedido = ParsePath(request);
        var arquivo = Combinar(pedido);

        // favicon.ico ausente: 204 em silêncio.
        if (pedido == "favicon.ico" && !Existe(arquivo)) return (204, null, Array.Empty<byte>());

        // O iOS/Safari sonda variantes de apple-touch-icon: serve o ícone padrão para qualquer uma.
        if (!Existe(arquivo) && IsAppleTouchIconProbe(pedido))
        {
            try { return (200, "image/png", File.ReadAllBytes(Path.Combine(webAssetsPath, "apple-touch-icon.png"))); }
            catch (Exception) { return (204, null, Array.Empty<byte>()); }
        }

        if (!Existe(arquivo) && (pedido == "index.html" || pedido.Length == 0))
            arquivo = Path.GetFullPath(Path.Combine(webAssetsPath, "index.html"));

        // Directory traversal (RNF-06): comparação por componentes de caminho.
        if (!IsInsideWebAssets(arquivo)) return Pagina404();
        try { return (200, GetContentType(arquivo), File.ReadAllBytes(arquivo)); }
        catch (Exception) { return Pagina404(); }
    }

    private string Combinar(string pedido)
    {
        // `appendingPathComponent` do Mac sempre acrescenta: "/etc/passwd" fica dentro da base.
        var relativo = pedido.TrimStart('/', '\\');
        try { return Path.GetFullPath(Path.Combine(webAssetsPath, relativo)); }
        catch (Exception) { return Path.Combine(webAssetsPath, "\0invalido"); }
    }

    private static bool Existe(string caminho) => File.Exists(caminho) || Directory.Exists(caminho);

    /// `hasPrefix` casaria no meio do nome da pasta (`web-assets-secreto`); compara por componentes.
    private bool IsInsideWebAssets(string arquivo)
    {
        var alvo = Resolver(arquivo);
        var base_ = Resolver(webAssetsPath);
        var cmp = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        var b = Componentes(base_);
        var a = Componentes(alvo);
        return a.Length >= b.Length && b.Zip(a).All(p => cmp.Equals(p.First, p.Second));
    }

    private static string[] Componentes(string caminho) =>
        caminho.Split(new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar }, StringSplitOptions.RemoveEmptyEntries);

    /// Segue um link simbólico no próprio arquivo (o `resolvingSymlinksInPath` do Mac).
    private static string Resolver(string caminho)
    {
        try
        {
            FileSystemInfo info = Directory.Exists(caminho) ? new DirectoryInfo(caminho) : new FileInfo(caminho);
            if (info.Exists && info.LinkTarget is not null && info.ResolveLinkTarget(true) is { } destino) return Path.GetFullPath(destino.FullName);
        }
        catch (Exception) { }
        return caminho;
    }

    private static bool IsAppleTouchIconProbe(string caminho)
    {
        var nome = caminho.Split('/').Last().ToLowerInvariant();
        return nome.StartsWith("apple-touch-icon", StringComparison.Ordinal) && nome.EndsWith(".png", StringComparison.Ordinal);
    }

    public static string ParsePath(string request)
    {
        var linha = request.Split("\r\n")[0];
        var partes = linha.Split(' ');
        if (partes.Length < 2) return "index.html";
        var bruto = partes[1];
        int q = bruto.IndexOf('?');
        if (q >= 0) bruto = bruto[..q];
        if (bruto == "/" || bruto.Length == 0) return "index.html";
        if (bruto.StartsWith('/')) bruto = bruto[1..];
        // Percent-encoded: nomes com espaço ou acento. A verificação de traversal roda depois.
        return PercentDecodificar(bruto) ?? bruto;
    }

    /// `removingPercentEncoding`: `nil` se a sequência for inválida ou não formar UTF-8.
    private static string? PercentDecodificar(string s)
    {
        var bytes = new List<byte>();
        for (int i = 0; i < s.Length; i++)
        {
            if (s[i] == '%')
            {
                if (i + 2 >= s.Length || !Uri.IsHexDigit(s[i + 1]) || !Uri.IsHexDigit(s[i + 2])) return null;
                bytes.Add(Convert.ToByte(s.Substring(i + 1, 2), 16));
                i += 2;
            }
            else bytes.AddRange(Encoding.UTF8.GetBytes(s[i].ToString()));
        }
        try { return new UTF8Encoding(false, true).GetString(bytes.ToArray()); }
        catch (DecoderFallbackException) { return null; }
    }

    public static string GetContentType(string caminho) => Path.GetExtension(caminho).TrimStart('.').ToLowerInvariant() switch
    {
        "html" or "htm" => "text/html; charset=utf-8",
        "css" => "text/css; charset=utf-8",
        "js" => "application/javascript; charset=utf-8",
        "json" => "application/json; charset=utf-8",
        "png" => "image/png",
        "jpg" or "jpeg" => "image/jpeg",
        "gif" => "image/gif",
        "svg" => "image/svg+xml",
        "ico" => "image/x-icon",
        "ttf" => "font/ttf",
        "webmanifest" => "application/manifest+json",
        _ => "application/octet-stream",
    };

    private static (int, string?, byte[]) Pagina404() => (404, "text/html; charset=utf-8", Encoding.UTF8.GetBytes(
        "<!doctype html><meta charset=utf-8><meta name=viewport content=\"width=device-width\"><title>AulaCast</title><h1>Página não encontrada</h1><p>Confira o endereço que o anfitrião passou</p>"));

    private static void Enviar(IConexao conexao, int status, string? tipo, byte[] corpo)
    {
        string cab = status switch
        {
            200 => $"HTTP/1.1 200 OK\r\nContent-Type: {tipo}\r\nContent-Length: {corpo.Length}\r\nAccess-Control-Allow-Origin: *\r\nConnection: close\r\n\r\n",
            204 => "HTTP/1.1 204 No Content\r\nConnection: close\r\n\r\n",
            _ => $"HTTP/1.1 404 Not Found\r\nContent-Type: text/html; charset=utf-8\r\nContent-Length: {corpo.Length}\r\nConnection: close\r\n\r\n",
        };
        conexao.Enviar(Encoding.UTF8.GetBytes(cab).Concat(corpo).ToArray());
        conexao.Encerrar();
    }
}
