namespace AulaCast.Core;

/// Uma linha da lista de participantes: uma PESSOA, não uma conexão (`LinhaDoAluno`, RF-20).
public sealed record LinhaDoAluno(string PessoaId, string Nome, IReadOnlyList<string> ConexoesIds, bool AVista,
    DateTime? MaoLevantadaEm, IReadOnlyList<string> ConexoesComMao, string Ip)
{
    public string Id => PessoaId;
    public int Conexoes => ConexoesIds.Count;
    public bool MaoLevantada => MaoLevantadaEm != null;
}

public static class Agrupamento
{
    /// Agrupa as conexões identificadas por pessoa (`agruparPorPessoa`). Mãos levantadas primeiro, pela hora;
    /// depois a ordem de chegada da primeira conexão de cada pessoa. Conexão sem pessoa vira uma pessoa própria.
    public static List<LinhaDoAluno> AgruparPorPessoa(IEnumerable<ConnectedClient> clientes, Func<string, string?> pessoaId,
        Func<string, string?>? nomeDaPessoa = null)
    {
        nomeDaPessoa ??= _ => null;
        var ordem = new List<string>();
        var grupos = new Dictionary<string, List<ConnectedClient>>();
        foreach (var c in clientes.Where(c => c.HasIdentified))
        {
            var chave = pessoaId(c.Id) ?? $"conexao:{c.Id}";
            if (!grupos.TryGetValue(chave, out var lista)) { ordem.Add(chave); grupos[chave] = lista = new(); }
            lista.Add(c);
        }
        var linhas = ordem.Select(chave =>
        {
            var cs = grupos[chave];
            var maos = cs.Where(c => c.IsHandRaised).ToList();
            return new LinhaDoAluno(chave, nomeDaPessoa(chave) ?? cs[0].Name, cs.Select(c => c.Id).ToList(),
                cs.Any(c => c.IsWatching), maos.Count == 0 ? null : maos.Min(c => c.HandRaisedAt!.Value),
                maos.Select(c => c.Id).ToList(), cs[0].IpAddress);
        }).ToList();
        var comMao = linhas.Where(l => l.MaoLevantada).OrderBy(l => l.MaoLevantadaEm).ToList();
        return comMao.Concat(linhas.Where(l => !l.MaoLevantada)).ToList();
    }
}
