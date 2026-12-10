namespace AulaCast.Core;

/// Lista de conexões e mãos levantadas (`ClientManagerService`).
public sealed class ClientManagerService : Observavel
{
    private readonly List<ConnectedClient> clients = new();
    public IReadOnlyList<ConnectedClient> Clients => clients;

    /// IPs de quem já se identificou nesta sessão (não cai quando alguém sai): denominador de "X de Y baixaram".
    private HashSet<string> ipsIdentificadosNaAula = new();

    private void Mudou() => Avisar(nameof(Clients));

    /// Registra preservando o id da conexão.
    public void AddOrUpdateClient(ConnectedClient client)
    {
        var i = clients.FindIndex(c => c.Id == client.Id);
        if (i >= 0) { clients[i].Name = client.Name; clients[i].IpAddress = client.IpAddress; }
        else clients.Add(client);
        Mudou();
    }

    public void AddOrUpdateClient(string name, string ip = "192.168.1.X")
    {
        var i = clients.FindIndex(c => c.Name == name);
        if (i >= 0)
        {
            if (!ip.Contains('X')) { clients[i].IpAddress = ip; Mudou(); }
        }
        else
        {
            AddOrUpdateClient(new ConnectedClient(name, ip, hasIdentified: true));
            ipsIdentificadosNaAula.Add(ip);
        }
    }

    /// Remove pelo id da conexão (nunca pelo nome: homônimos).
    public void RemoveClient(string id)
    {
        var i = clients.FindIndex(c => c.Id == id);
        if (i < 0) return;
        clients.RemoveAt(i);
        Mudou();
    }

    public void Identify(string clientId, string name)
    {
        var c = clients.Find(x => x.Id == clientId);
        if (c == null || name.Length == 0) return;
        c.Name = name;
        c.HasIdentified = true;
        ipsIdentificadosNaAula.Add(c.IpAddress);
        Mudou();
    }

    /// Levantar de novo com a mão no alto mantém o lugar na fila.
    public void SetHandRaised(string clientId, bool isRaised, DateTime? instante = null)
    {
        var c = clients.Find(x => x.Id == clientId);
        if (c == null) return;
        if (isRaised)
        {
            if (c.HandRaisedAt != null) return;
            c.HandRaisedAt = instante ?? DateTime.Now;
        }
        else
        {
            if (c.HandRaisedAt == null) return;
            c.HandRaisedAt = null;
        }
        Mudou();
    }

    public void SetWatching(string clientId, bool isWatching)
    {
        var c = clients.Find(x => x.Id == clientId);
        if (c == null) return;
        c.IsWatching = isWatching;
        Mudou();
    }

    /// Só quem já disse o nome aparece na lista do anfitrião.
    public List<ConnectedClient> IdentifiedClients => clients.Where(c => c.HasIdentified).ToList();

    /// Mãos levantadas primeiro (ordem de quem levantou), depois a ordem de chegada.
    public List<ConnectedClient> IdentifiedClientsInListOrder
    {
        get
        {
            var alunos = IdentifiedClients;
            var comMao = alunos.Where(c => c.IsHandRaised).OrderBy(c => c.HandRaisedAt ?? DateTime.MaxValue);
            return comMao.Concat(alunos.Where(c => !c.IsHandRaised)).ToList();
        }
    }

    public int HandRaisedCount => IdentifiedClients.Count(c => c.IsHandRaised);
    public int WatchingCount => IdentifiedClients.Count(c => c.IsWatching);
    public int TotalIdentificadosNaAula => ipsIdentificadosNaAula.Count;

    public void ReiniciarHistoricoDaAula() => ipsIdentificadosNaAula.Clear();

    public void ReiniciarHistoricoMantendoConectados() =>
        ipsIdentificadosNaAula = IdentifiedClients.Select(c => c.IpAddress).ToHashSet();
}
