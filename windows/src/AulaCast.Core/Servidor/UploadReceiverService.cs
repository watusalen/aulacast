using System.Globalization;
using System.Text;

namespace AulaCast.Core;

/// Arquivo que um participante enviou ao anfitrião (ADR-013).
public sealed record ArquivoRecebido(string Nome, string De, string Caminho, long Tamanho)
{
    public string Id { get; init; } = Guid.NewGuid().ToString().ToUpperInvariant();
    public DateTime RecebidoEm { get; init; } = DateTime.Now;
}

/// Um envio em curso, para o anfitrião ver "Recebendo… 62%". `Andando == false` avisa que acabou (ou falhou).
public sealed record EnvioEmAndamento(string Id, string De, string Nome, long Tamanho, long Recebidos, bool Andando)
{
    public double Fracao => Tamanho > 0 ? Math.Min(1, (double)Recebidos / Tamanho) : 0;
}

/// Por que um pedido de envio foi recusado (o texto vai para o participante).
public enum RecusaDeEnvio { Desligado, Grande, Vazio, NomeInvalido, Ocupado, JaEnviando }

public static class RecusaDeEnvioTexto
{
    /// O `rawValue` do Mac, que vai no `reason` do `UPLOAD_REJECTED`.
    public static string Codigo(this RecusaDeEnvio r) => r switch
    {
        RecusaDeEnvio.Desligado => "desligado",
        RecusaDeEnvio.Grande => "grande",
        RecusaDeEnvio.Vazio => "vazio",
        RecusaDeEnvio.NomeInvalido => "nomeInvalido",
        RecusaDeEnvio.Ocupado => "ocupado",
        _ => "jaEnviando",
    };

    public static string Mensagem(this RecusaDeEnvio r, long limiteBytes) => r switch
    {
        RecusaDeEnvio.Desligado => "O anfitrião não está recebendo arquivos agora",
        RecusaDeEnvio.Grande => $"O arquivo passa do limite de {UploadReceiverService.Formatar(limiteBytes)}",
        RecusaDeEnvio.Vazio => "O arquivo está vazio",
        RecusaDeEnvio.NomeInvalido => "Esse nome de arquivo não pode ser usado",
        RecusaDeEnvio.Ocupado => "Muitos envios ao mesmo tempo. Tente de novo em instantes",
        _ => "Você já tem um envio em andamento",
    };
}

/// Recebe arquivos dos participantes (ADR-013), em duas etapas: o pedido pelo WebSocket devolve um
/// bilhete de uso único; o `POST /upload/<bilhete>` traz o corpo, gravado aos poucos em disco e
/// jogado fora se passar do combinado. O servidor confere nome, tamanho e destino.
public sealed class UploadReceiverService
{
    public const long LimitePadrao = 10_000_000;
    public static readonly long[] LimitesPermitidos = new long[] { 10, 25, 50, 100, 200, 500 }.Select(m => m * 1_000_000).ToArray();
    public const string RotaDoEnvio = "/upload/";
    public const int MaxEnviosSimultaneos = 4;
    public const double ValidadeDoBilhete = 120;
    public static double OciosoMax { get; set; } = 30;
    public const int MaxNomeDeArquivo = 120;

    private sealed record Bilhete(string ClientId, string De, string Nome, long Tamanho, DateTime ValidoAte);

    private readonly object trava = new();
    private bool ligado;
    private long limiteBytes = LimitePadrao;
    private string pasta = PastasDoApp.Recebidos;
    private readonly Dictionary<string, Bilhete> bilhetes = new();
    private readonly HashSet<string> emAndamento = new();
    private int ativos;

    public Action<ArquivoRecebido>? AoReceber { get; set; }
    public Action<EnvioEmAndamento>? AoAndamento { get; set; }
    public Func<DateTime> Agora { get; set; } = () => DateTime.Now;

    public void Configurar(bool ligado, long limiteBytes, string pasta)
    {
        lock (trava) { this.ligado = ligado; this.limiteBytes = limiteBytes; this.pasta = pasta; }
    }

    public (bool Ligado, long LimiteBytes) Configuracao
    {
        get { lock (trava) return (ligado, limiteBytes); }
    }

    /// Para a próxima sessão: ninguém continua um envio da aula passada.
    public void Reset()
    {
        lock (trava) { bilhetes.Clear(); emAndamento.Clear(); ativos = 0; }
    }

    public Resultado<string, RecusaDeEnvio> Pedir(string clientId, string de, string arquivo, long tamanho)
    {
        lock (trava)
        {
            if (!ligado) return Resultado<string, RecusaDeEnvio>.Falha(RecusaDeEnvio.Desligado);
            if (tamanho <= 0) return Resultado<string, RecusaDeEnvio>.Falha(RecusaDeEnvio.Vazio);
            if (tamanho > limiteBytes) return Resultado<string, RecusaDeEnvio>.Falha(RecusaDeEnvio.Grande);
            if (NomeLimpo(arquivo) is null) return Resultado<string, RecusaDeEnvio>.Falha(RecusaDeEnvio.NomeInvalido);
            var t = Agora();
            foreach (var vencido in bilhetes.Where(b => b.Value.ValidoAte <= t).Select(b => b.Key).ToList()) bilhetes.Remove(vencido);
            if (emAndamento.Contains(clientId) || bilhetes.Values.Any(b => b.ClientId == clientId))
                return Resultado<string, RecusaDeEnvio>.Falha(RecusaDeEnvio.JaEnviando);
            if (ativos + bilhetes.Count >= MaxEnviosSimultaneos) return Resultado<string, RecusaDeEnvio>.Falha(RecusaDeEnvio.Ocupado);
            var token = Guid.NewGuid().ToString().ToUpperInvariant();
            bilhetes[token] = new Bilhete(clientId, de, arquivo, tamanho, t.AddSeconds(ValidadeDoBilhete));
            return Resultado<string, RecusaDeEnvio>.Sucesso(token);
        }
    }

    // MARK: Nome e destino

    /// Tira caminho, caracteres de controle e pontos do começo; limita o tamanho mantendo a extensão.
    public static string? NomeLimpo(string bruto)
    {
        var partes = bruto.Split('/', '\\', ':').Where(p => p.Length > 0).ToList();
        var semCaminho = partes.Count > 0 ? partes[^1] : "";
        var sb = new StringBuilder();
        foreach (var r in semCaminho.EnumerateRunes())
        {
            var cat = Rune.GetUnicodeCategory(r);
            if (cat is UnicodeCategory.Control or UnicodeCategory.Format) continue;
            sb.Append(r.ToString());
        }
        var nome = sb.ToString().Trim();
        while (nome.StartsWith('.')) nome = nome[1..];
        if (nome.Length == 0) return null;
        if (Texto.Comprimento(nome) > MaxNomeDeArquivo)
        {
            var ext = Extensao(nome);
            var sufixo = ext.Length == 0 || Texto.Comprimento(ext) > 12 ? "" : "." + ext;
            nome = Texto.Prefixo(nome, MaxNomeDeArquivo - Texto.Comprimento(sufixo)) + sufixo;
        }
        return nome;
    }

    /// `pathExtension` do NSString: depois do último ponto, se ele não for o primeiro caractere.
    internal static string Extensao(string nome)
    {
        int i = nome.LastIndexOf('.');
        return i > 0 && i < nome.Length - 1 ? nome[(i + 1)..] : "";
    }

    internal static string SemExtensao(string nome)
    {
        int i = nome.LastIndexOf('.');
        return i > 0 && i < nome.Length - 1 ? nome[..i] : nome;
    }

    /// Mesmo nome na pasta, com " (2)", " (3)"... antes da extensão se já existir.
    public static string CaminhoLivre(string pasta, string nome)
    {
        var caminho = Path.Combine(pasta, nome);
        if (!File.Exists(caminho) && !Directory.Exists(caminho)) return caminho;
        var b = SemExtensao(nome);
        var ext = Extensao(nome);
        for (int n = 2; ; n++)
        {
            caminho = Path.Combine(pasta, ext.Length == 0 ? $"{b} ({n})" : $"{b} ({n}).{ext}");
            if (!File.Exists(caminho) && !Directory.Exists(caminho)) return caminho;
        }
    }

    /// "10 MB" (1 MB = 1.000.000 bytes, como o Finder).
    public static string Formatar(long bytes) => bytes >= 1_000_000 ? $"{bytes / 1_000_000} MB" : $"{bytes / 1000} KB";

    // MARK: Corpo

    /// Atende `POST /upload/<bilhete>`. `inicio` é o que já chegou do corpo junto com o cabeçalho.
    public async Task Serve(IConexao conexao, string caminho, string cabecalhos, byte[] inicio)
    {
        var token = caminho[RotaDoEnvio.Length..];
        Bilhete? b;
        bool valido;
        string pastaBase;
        lock (trava)
        {
            bilhetes.Remove(token, out b);
            valido = b is not null && b.ValidoAte > Agora();
            pastaBase = pasta;
            if (valido) { emAndamento.Add(b!.ClientId); ativos++; }
        }
        if (!valido || b is null) { Responder(conexao, 403, "{\"ok\":false,\"erro\":\"Envio não autorizado\"}"); return; }
        if (ContentLength(cabecalhos) != b.Tamanho)
        {
            Terminar(b);
            Responder(conexao, 400, "{\"ok\":false,\"erro\":\"Tamanho diferente do combinado\"}");
            return;
        }

        var quem = NomeLimpo(b.De) ?? "Participante";
        var diretorio = Path.Combine(pastaBase, Agora().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), quem);
        var temporario = Path.Combine(diretorio, $".{token}.parte");
        FileStream arquivo;
        try
        {
            Directory.CreateDirectory(diretorio);
            arquivo = new FileStream(temporario, FileMode.Create, FileAccess.Write, FileShare.None);
        }
        catch (Exception)
        {
            Terminar(b);
            Responder(conexao, 500, "{\"ok\":false,\"erro\":\"Não foi possível gravar o arquivo\"}");
            return;
        }
        await new Recebimento(token, conexao, b, arquivo, temporario, diretorio, this).Executar(inicio).ConfigureAwait(false);
    }

    private void Terminar(Bilhete b)
    {
        lock (trava) { emAndamento.Remove(b.ClientId); ativos = Math.Max(0, ativos - 1); }
    }

    public static long? ContentLength(string req)
    {
        foreach (var linha in req.Split("\r\n").Skip(1))
        {
            int i = linha.IndexOf(':');
            if (i < 0) continue;
            if (linha[..i].Trim().Equals("content-length", StringComparison.OrdinalIgnoreCase))
                return long.TryParse(linha[(i + 1)..].Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var v) ? v : null;
        }
        return null;
    }

    internal static void Responder(IConexao conexao, int status, string json)
    {
        var texto = status switch
        {
            200 => "OK", 400 => "Bad Request", 403 => "Forbidden", 408 => "Request Timeout",
            413 => "Payload Too Large", 500 => "Internal Server Error", _ => "Error",
        };
        var corpo = Encoding.UTF8.GetBytes(json);
        var cab = $"HTTP/1.1 {status} {texto}\r\nContent-Type: application/json; charset=utf-8\r\nContent-Length: {corpo.Length}\r\nCache-Control: no-store\r\nConnection: close\r\n\r\n";
        conexao.Enviar(Encoding.UTF8.GetBytes(cab).Concat(corpo).ToArray());
        conexao.Encerrar();
    }

    /// Estado de um envio em curso.
    private sealed class Recebimento
    {
        private readonly string token;
        private readonly IConexao conexao;
        private readonly Bilhete bilhete;
        private readonly FileStream arquivo;
        private readonly string temporario, diretorio;
        private readonly UploadReceiverService servico;
        private long recebidos;
        private int ultimoPct = -1;
        private bool fim;

        public Recebimento(string token, IConexao conexao, Bilhete bilhete, FileStream arquivo, string temporario, string diretorio, UploadReceiverService servico)
        {
            this.token = token; this.conexao = conexao; this.bilhete = bilhete; this.arquivo = arquivo;
            this.temporario = temporario; this.diretorio = diretorio; this.servico = servico;
        }

        private void Avisar(bool andando, bool forcar = false)
        {
            int pct = bilhete.Tamanho > 0 ? (int)(recebidos * 100 / bilhete.Tamanho) : 0;
            if (!forcar && pct < ultimoPct + 2) return;
            ultimoPct = pct;
            servico.AoAndamento?.Invoke(new EnvioEmAndamento(token, bilhete.De, NomeLimpo(bilhete.Nome) ?? "arquivo", bilhete.Tamanho, recebidos, andando));
        }

        public async Task Executar(byte[] inicio)
        {
            Avisar(true, forcar: true);
            if (inicio.Length > 0) Gravar(inicio);
            var buffer = new byte[256 * 1024];
            while (!fim)
            {
                if (recebidos >= bilhete.Tamanho) { Concluir(); return; }
                var leitura = conexao.ReceberAsync(buffer);
                var prazo = Task.Delay(TimeSpan.FromSeconds(OciosoMax));
                if (await Task.WhenAny(leitura, prazo).ConfigureAwait(false) == prazo)
                {
                    Abortar((408, "Envio parado"));
                    return;
                }
                int n;
                try { n = await leitura.ConfigureAwait(false); }
                catch (Exception) { Abortar(null); return; }
                if (n > 0) Gravar(buffer.AsSpan(0, n).ToArray());
                if (fim) return;
                if (n == 0 && recebidos < bilhete.Tamanho) { Abortar(null); return; }
            }
        }

        private void Gravar(byte[] dados)
        {
            if (fim) return;
            if (recebidos + dados.Length > bilhete.Tamanho) { Abortar((413, "Arquivo maior que o combinado")); return; }
            try { arquivo.Write(dados); recebidos += dados.Length; Avisar(true); }
            catch (Exception) { Abortar((500, "Não foi possível gravar o arquivo")); }
        }

        private void Concluir()
        {
            if (fim) return;
            fim = true;
            try { arquivo.Dispose(); } catch { }
            var nome = NomeLimpo(bilhete.Nome) ?? "arquivo";
            var destino = CaminhoLivre(diretorio, nome);
            try { File.Move(temporario, destino); }
            catch (Exception)
            {
                try { File.Delete(temporario); } catch { }
                servico.Terminar(bilhete);
                Responder(conexao, 500, "{\"ok\":false,\"erro\":\"Não foi possível gravar o arquivo\"}");
                return;
            }
            servico.Terminar(bilhete);
            Avisar(false, forcar: true);
            servico.AoReceber?.Invoke(new ArquivoRecebido(Path.GetFileName(destino), bilhete.De, destino, bilhete.Tamanho) { Id = token });
            Responder(conexao, 200, "{\"ok\":true}");
        }

        /// Apaga o que foi gravado. Com `resposta`, ainda conta ao navegador; sem, a conexão já caiu.
        private void Abortar((int Status, string Motivo)? resposta)
        {
            if (fim) return;
            fim = true;
            try { arquivo.Dispose(); } catch { }
            try { File.Delete(temporario); } catch { }
            servico.Terminar(bilhete);
            Avisar(false, forcar: true);
            if (resposta is { } r) Responder(conexao, r.Status, $"{{\"ok\":false,\"erro\":\"{r.Motivo}\"}}");
            else conexao.Cancelar();
        }
    }
}
