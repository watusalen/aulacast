using System.Globalization;
using System.Text;

namespace AulaCast.Core;

/// Um nome que a pessoa usou (ADR-005). `ViaIP`: ligado a uma pessoa reconhecida pelo IP com outro nome.
public sealed record NomeUsado(string Nome, DateTime PrimeiraVez, DateTime UltimaVez, bool ViaIP, bool Atual)
{
    internal string Chave { get; init; } = "";
}

/// Uma conexão da pessoa (um navegador aberto).
public sealed record ConexaoDaPessoa(string Id, string Nome, DateTime EntrouAs, DateTime? SaiuAs, string? Descricao, bool Visivel)
{
    public bool Ativa => SaiuAs == null;
}

/// Números de um participante para o painel do anfitrião (RF-20). Tempos em segundos.
public sealed record AttendanceSummary(string PessoaId, string? Nome, IReadOnlyList<NomeUsado> Nomes,
    IReadOnlyList<ConexaoDaPessoa> Conexoes, DateTime? UltimaSaidaAs, bool Conectada, string Ip, DateTime EntrouAs,
    double NaAula, double AVista, int Saidas, double MaiorTrecho, int Desconexoes)
{
    public double FracaoAVista => NaAula > 0 ? Math.Min(1, AVista / NaAula) : 0;
}

public static class Duracao
{
    /// "42 s", "42 min 10 s", "1 h 02 min" (`formatarDuracao`).
    public static string Formatar(double segundos)
    {
        var total = (int)Math.Max(0, segundos);
        if (total < 60) return $"{total} s";
        if (total < 3600) return $"{total / 60} min {total % 60:00} s";
        return $"{total / 3600} h {total % 3600 / 60:00} min";
    }
}

/// Tempo de cada participante na transmissão (`AttendanceLedger`), O(1) por evento. Veja o Swift para o raciocínio.
/// Identidade (ADR-005): mesmo IP é a mesma pessoa; senão, o nome normalizado junta com quem não tem conexão aberta.
public sealed class AttendanceLedger
{
    public const int MaxNomes = 20;

    private sealed class Pessoa
    {
        public readonly string Id = Guid.NewGuid().ToString().ToUpperInvariant();
        public string Ip = "";
        public List<NomeUsado> Nomes = new();
        public List<ConexaoDaPessoa> Registros = new();
        public DateTime? UltimaSaida;
        public string? Nome;
        public HashSet<string> Ips = new();
        public HashSet<string> Chaves = new();
        public DateTime EntrouAs;
        public double NaAula, AVista, Maior, Trecho, Relogio;
        public int Saidas, Desconexoes, Conexoes, Visiveis;
        public bool JaConectou;

        public Pessoa(DateTime entrouAs) { EntrouAs = entrouAs; }

        public void Somar(double agora)
        {
            var delta = Math.Max(0, agora - Relogio);
            Relogio = agora;
            if (Conexoes > 0) NaAula += delta;
            if (Visiveis > 0) { AVista += delta; Trecho += delta; Maior = Math.Max(Maior, Trecho); }
        }

        public void RegistrarNome(string nome, string chave, DateTime instante, bool viaIP, DateTime? ultima = null)
        {
            var fim = ultima ?? instante;
            var i = Nomes.FindIndex(n => n.Chave == chave);
            if (i >= 0)
            {
                var n = Nomes[i];
                Nomes[i] = n with { PrimeiraVez = Min(n.PrimeiraVez, instante), UltimaVez = Max(n.UltimaVez, fim), Atual = false };
            }
            else
            {
                Nomes.Add(new NomeUsado(nome, instante, fim, viaIP, false) { Chave = chave });
                Ordenar(Nomes, n => n.PrimeiraVez);
                if (Nomes.Count > MaxNomes) Nomes.RemoveAt(0);
            }
        }

        public void RegistrarConexao(string id, string nome, DateTime entrouAs, bool visivel)
        {
            var i = Registros.FindIndex(r => r.Id == id);
            if (i >= 0) { Registros[i] = Registros[i] with { Nome = nome, Visivel = visivel }; return; }
            Registros.Add(new ConexaoDaPessoa(id, nome, entrouAs, null, null, visivel));
            Ordenar(Registros, r => r.EntrouAs);
            if (Registros.Count > MaxNomes)
            {
                var j = Registros.FindIndex(r => !r.Ativa);
                Registros.RemoveAt(j >= 0 ? j : 0);
            }
        }

        public void AlterarConexao(string id, DateTime? saiuAs = null, string? descricao = null, bool? visivel = null)
        {
            var i = Registros.FindIndex(r => r.Id == id);
            if (i < 0) return;
            var r = Registros[i];
            Registros[i] = r with { SaiuAs = saiuAs ?? r.SaiuAs, Descricao = descricao ?? r.Descricao, Visivel = visivel ?? r.Visivel };
        }

        /// Reconexão do MESMO navegador (mesmo nome e descrição, já encerrado) reaproveita o registro antigo.
        public void ReaproveitarRegistroEncerrado(string id)
        {
            var i = Registros.FindIndex(r => r.Id == id);
            if (i < 0 || Registros[i].Descricao is not { } descricao) return;
            var novo = Registros[i];
            var chave = Normalizar(novo.Nome);
            var j = -1;
            for (var k = 0; k < Registros.Count; k++)
            {
                var r = Registros[k];
                if (r.Ativa || r.Descricao != descricao || Normalizar(r.Nome) != chave) continue;
                // `max(by:)` do Swift devolve o ÚLTIMO entre os empatados.
                if (j < 0 || (Registros[j].SaiuAs ?? DateTime.MinValue) <= (r.SaiuAs ?? DateTime.MinValue)) j = k;
            }
            if (j < 0) return;
            var antigo = Registros[j];
            Registros[j] = new ConexaoDaPessoa(id, novo.Nome, antigo.EntrouAs, null, descricao, novo.Visivel);
            Registros.RemoveAt(i);
        }

        public void PerdeuAVista() { Saidas++; Trecho = 0; }
    }

    private sealed class Conexao
    {
        public Pessoa Pessoa = null!;
        public string Ip = "";
        public bool Visivel;
        public DateTime Desde;
    }

    private readonly object trava = new();
    private readonly Func<DateTime> agoraDoSistema;
    private bool corre;
    private double acumulado;
    private DateTime ultimoInstante;
    private readonly Dictionary<string, Conexao> conexoes = new();
    private Dictionary<string, Pessoa> porIP = new();
    private Dictionary<string, Pessoa> porNome = new();
    private HashSet<Pessoa> pessoas = new();
    private Dictionary<string, Pessoa> porId = new();
    private Dictionary<string, string> fusoes = new();

    public AttendanceLedger(Func<DateTime>? clock = null)
    {
        agoraDoSistema = clock ?? (() => DateTime.Now);
        ultimoInstante = agoraDoSistema();
    }

    public void SetAccruing(bool ligado, DateTime? at = null)
    {
        lock (trava) { Avancar(at ?? agoraDoSistema()); corre = ligado; }
    }

    /// Nova aula: zera os números, mantém quem está conectado e esquece quem saiu (menos os `preservando`).
    public void Reset(DateTime? at = null, ISet<string>? preservando = null)
    {
        preservando ??= new HashSet<string>();
        lock (trava)
        {
            acumulado = 0;
            var instante = at ?? agoraDoSistema();
            ultimoInstante = instante;
            pessoas = pessoas.Where(p => p.Conexoes > 0 || preservando.Contains(p.Id)).ToHashSet();
            porIP = porIP.Where(kv => pessoas.Contains(kv.Value)).ToDictionary(kv => kv.Key, kv => kv.Value);
            porNome = porNome.Where(kv => pessoas.Contains(kv.Value)).ToDictionary(kv => kv.Key, kv => kv.Value);
            porId = porId.Where(kv => pessoas.Contains(kv.Value)).ToDictionary(kv => kv.Key, kv => kv.Value);
            fusoes = fusoes.Where(kv => preservando.Contains(kv.Value)).ToDictionary(kv => kv.Key, kv => kv.Value);
            foreach (var p in pessoas)
            {
                if (!preservando.Contains(p.Id)) p.Registros.RemoveAll(r => !r.Ativa);
                p.NaAula = 0; p.AVista = 0; p.Saidas = 0; p.Maior = 0; p.Trecho = 0; p.Desconexoes = 0; p.Relogio = 0;
                p.EntrouAs = Max(p.EntrouAs, instante);
                p.Ips = p.Ips.Where(ip => porIP.TryGetValue(ip, out var x) && ReferenceEquals(x, p)).ToHashSet();
                p.Chaves = p.Chaves.Where(c => porNome.TryGetValue(c, out var x) && ReferenceEquals(x, p)).ToHashSet();
            }
        }
    }

    public void Connected(string clientId, string ip, bool visible = true, DateTime? at = null)
    {
        lock (trava)
        {
            var instante = at ?? agoraDoSistema();
            Avancar(instante);
            if (conexoes.ContainsKey(clientId)) return;
            var p = porIP.TryGetValue(ip, out var achada) ? achada : NovaPessoa(ip, instante);
            p.Somar(acumulado);
            if (p.Conexoes == 0 && p.JaConectou) p.Desconexoes++;
            p.JaConectou = true;
            p.Ip = ip;
            p.Conexoes++;
            if (visible) p.Visiveis++;
            conexoes[clientId] = new Conexao { Pessoa = p, Ip = ip, Visivel = visible, Desde = instante };
        }
    }

    public void Identified(string clientId, string name, DateTime? at = null)
    {
        lock (trava)
        {
            Avancar(at ?? agoraDoSistema());
            if (!conexoes.TryGetValue(clientId, out var conexao) || name.Length == 0) return;
            var instante = at ?? agoraDoSistema();
            var chave = Normalizar(name);
            var p = conexao.Pessoa;
            var viaIP = p.Nome != null && Normalizar(p.Nome) != chave;
            if (porNome.TryGetValue(chave, out var outra) && !ReferenceEquals(outra, p) && outra.Conexoes == 0)
                p = Fundir(p, outra);
            p.RegistrarNome(name, chave, instante, viaIP);
            p.RegistrarConexao(clientId, name, conexao.Desde, conexao.Visivel);
            p.Nome = name;
            p.Chaves.Add(chave);
            if (!porNome.TryGetValue(chave, out var dono) || ReferenceEquals(dono, p)) porNome[chave] = p;
        }
    }

    public void Visibility(string clientId, bool visible, DateTime? at = null)
    {
        lock (trava)
        {
            Avancar(at ?? agoraDoSistema());
            if (!conexoes.TryGetValue(clientId, out var c) || c.Visivel == visible) return;
            var p = c.Pessoa;
            p.Somar(acumulado);
            c.Visivel = visible;
            p.AlterarConexao(clientId, visivel: visible);
            if (visible) p.Visiveis++;
            else { p.Visiveis--; if (p.Visiveis == 0) p.PerdeuAVista(); }
        }
    }

    public void Disconnected(string clientId, DateTime? at = null)
    {
        lock (trava)
        {
            Avancar(at ?? agoraDoSistema());
            if (!conexoes.Remove(clientId, out var c)) return;
            var p = c.Pessoa;
            p.Somar(acumulado);
            p.Conexoes--;
            p.UltimaSaida = at ?? agoraDoSistema();
            p.AlterarConexao(clientId, saiuAs: p.UltimaSaida);
            if (c.Visivel) { p.Visiveis--; if (p.Visiveis == 0) p.PerdeuAVista(); }
        }
    }

    public AttendanceSummary? Resumo(string clientId, DateTime? agora = null)
    {
        lock (trava) return conexoes.TryGetValue(clientId, out var c) ? ResumoDe(c.Pessoa, c.Ip, agora) : null;
    }

    /// Funciona também depois que a pessoa saiu.
    public AttendanceSummary? ResumoDaPessoa(string pessoaId, DateTime? agora = null)
    {
        lock (trava) return porId.TryGetValue(pessoaId, out var p) ? ResumoDe(p, p.Ip, agora) : null;
    }

    public void Environment(string clientId, string userAgent)
    {
        lock (trava)
        {
            if (!conexoes.TryGetValue(clientId, out var c) || NavegadorDetectado.Descrever(userAgent) is not { } texto) return;
            c.Pessoa.AlterarConexao(clientId, descricao: texto);
            c.Pessoa.ReaproveitarRegistroEncerrado(clientId);
        }
    }

    public string? PessoaId(string clientId)
    {
        lock (trava) return conexoes.TryGetValue(clientId, out var c) ? c.Pessoa.Id : null;
    }

    public string IdAtual(string id)
    {
        lock (trava)
        {
            var atual = id;
            while (fusoes.TryGetValue(atual, out var proximo) && proximo != atual) atual = proximo;
            return atual;
        }
    }

    public string? PessoaIdPorNome(string nome)
    {
        lock (trava) return porNome.TryGetValue(Normalizar(nome), out var p) ? p.Id : null;
    }

    /// Só quem tem nome, do que entrou primeiro ao último.
    public List<AttendanceSummary> Todos(DateTime? agora = null)
    {
        lock (trava)
            return pessoas.Where(p => p.Nome != null)
                .OrderBy(p => p.EntrouAs).ThenBy(p => p.Id, StringComparer.Ordinal)
                .Select(p => ResumoDe(p, p.Ip, agora)).ToList();
    }

    /// Tempos por nome para o `fim` do arquivo de métricas.
    public Dictionary<string, Dictionary<string, object>> TemposPorNome(DateTime? agora = null)
    {
        lock (trava)
        {
            var rel = RelogioEm(agora ?? agoraDoSistema());
            var saida = new Dictionary<string, Dictionary<string, object>>();
            foreach (var p in pessoas)
            {
                if (p.Nome == null) continue;
                var delta = Math.Max(0, rel - p.Relogio);
                var vista = p.Visiveis > 0 ? delta : 0;
                var naAula = p.NaAula + (p.Conexoes > 0 ? delta : 0);
                var aVista = p.AVista + vista;
                saida[p.Nome] = new()
                {
                    ["naAulaS"] = Arred(naAula), ["aVistaS"] = Arred(aVista),
                    ["aVistaPct"] = naAula > 0 ? Arred(Math.Min(1, aVista / naAula) * 1000) / 10 : 0.0,
                    ["saidas"] = p.Saidas, ["maiorTrechoS"] = Arred(Math.Max(p.Maior, p.Trecho + vista)),
                };
            }
            return saida;
        }
    }

    /// `rounded()` do Swift arredonda meio para longe do zero.
    private static double Arred(double v) => Math.Round(v, MidpointRounding.AwayFromZero);

    private AttendanceSummary ResumoDe(Pessoa p, string ip, DateTime? agora)
    {
        var delta = Math.Max(0, RelogioEm(agora ?? agoraDoSistema()) - p.Relogio);
        var vista = p.Visiveis > 0 ? delta : 0;
        var atual = p.Nome == null ? null : Normalizar(p.Nome);
        return new AttendanceSummary(p.Id, p.Nome, p.Nomes.Select(n => n with { Atual = n.Chave == atual }).ToList(),
            p.Registros.ToList(), p.UltimaSaida, p.Conexoes > 0, ip, p.EntrouAs,
            p.NaAula + (p.Conexoes > 0 ? delta : 0), p.AVista + vista, p.Saidas, Math.Max(p.Maior, p.Trecho + vista), p.Desconexoes);
    }

    private double RelogioEm(DateTime instante) =>
        acumulado + (corre ? Math.Max(0, (instante - ultimoInstante).TotalSeconds) : 0);

    private void Avancar(DateTime instante)
    {
        acumulado = RelogioEm(instante);
        ultimoInstante = Max(ultimoInstante, instante);
    }

    private Pessoa NovaPessoa(string ip, DateTime entrouAs)
    {
        var p = new Pessoa(entrouAs) { Relogio = acumulado };
        p.Ips.Add(ip);
        porId[p.Id] = p;
        porIP[ip] = p;
        pessoas.Add(p);
        return p;
    }

    private Pessoa Fundir(Pessoa origem, Pessoa destino)
    {
        origem.Somar(acumulado);
        destino.Somar(acumulado);
        destino.NaAula += origem.NaAula;
        destino.AVista += origem.AVista;
        destino.Saidas += origem.Saidas;
        destino.Maior = Math.Max(destino.Maior, origem.Maior);
        destino.Trecho = origem.Trecho;
        destino.Desconexoes += origem.Desconexoes + 1;
        destino.Conexoes += origem.Conexoes;
        destino.Visiveis += origem.Visiveis;
        destino.EntrouAs = Min(destino.EntrouAs, origem.EntrouAs);
        foreach (var ip in origem.Ips) { porIP[ip] = destino; destino.Ips.Add(ip); }
        foreach (var chave in origem.Chaves)
            if (porNome.TryGetValue(chave, out var d) && ReferenceEquals(d, origem)) porNome[chave] = destino;
        foreach (var c in conexoes.Values) if (ReferenceEquals(c.Pessoa, origem)) c.Pessoa = destino;
        foreach (var r in origem.Registros) if (!destino.Registros.Any(x => x.Id == r.Id)) destino.Registros.Add(r);
        Ordenar(destino.Registros, r => r.EntrouAs);
        if (destino.Registros.Count > MaxNomes) destino.Registros.RemoveRange(0, destino.Registros.Count - MaxNomes);
        foreach (var n in origem.Nomes) destino.RegistrarNome(n.Nome, n.Chave, n.PrimeiraVez, n.ViaIP, n.UltimaVez);
        if (origem.UltimaSaida is { } saida) destino.UltimaSaida = Max(destino.UltimaSaida ?? saida, saida);
        foreach (var id in porId.Where(kv => ReferenceEquals(kv.Value, origem)).Select(kv => kv.Key).ToList()) porId[id] = destino;
        fusoes[origem.Id] = destino.Id;
        pessoas.Remove(origem);
        return destino;
    }

    /// Minúsculas, sem acentos e sem espaços repetidos nem nas pontas.
    public static string Normalizar(string nome)
    {
        var decomposto = nome.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(decomposto.Length);
        foreach (var ch in decomposto)
            if (CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark) sb.Append(ch);
        var semAcento = sb.ToString().Normalize(NormalizationForm.FormC).ToLowerInvariant();
        return string.Join(' ', semAcento.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    }

    private static DateTime Min(DateTime a, DateTime b) => a < b ? a : b;
    private static DateTime Max(DateTime a, DateTime b) => a > b ? a : b;
    /// Ordenação estável, como `sort` do Swift na prática para estes tamanhos.
    private static void Ordenar<T>(List<T> lista, Func<T, DateTime> chave)
    {
        var ordenada = lista.OrderBy(chave).ToList();
        lista.Clear();
        lista.AddRange(ordenada);
    }
}
