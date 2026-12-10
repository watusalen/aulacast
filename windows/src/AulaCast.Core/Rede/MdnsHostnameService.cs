using System.Net;
using System.Net.Sockets;
using System.Text;

namespace AulaCast.Core;

/// Canal do mDNS: envia ao grupo 224.0.0.251:5353 e entrega o que chega, com o IP de quem mandou.
public interface ITransporteMdns : IDisposable
{
    void Enviar(byte[] pacote);
    Action<byte[], IPAddress>? AoReceber { get; set; }
}

/// Registra `aulacast.local` na rede local por Multicast DNS (RFC 6762), como o
/// `MDNSHostnameService` do Mac. O Windows não tem API para registrar um A record avulso com
/// aviso de conflito, então o próprio serviço faz o protocolo: sonda o nome (3 perguntas, 250 ms),
/// anuncia, responde às perguntas e o retira ao parar.
///
/// Duas transmissões na mesma rede: quem acha o nome em uso tenta `aulacast-2.local`,
/// `aulacast-3.local`... O nome só é divulgado (`OnHostnameChange`) depois da sondagem, e é retirado
/// (`null`) no instante em que se perde; sem nome, o painel mostra o IP.
public sealed class MdnsHostnameService : INomeNaRede, IDisposable
{
    public const string BaseLabel = "aulacast";
    public const int MaxAttempts = 20;
    public const uint Ttl = 120;
    public const double IntervaloDaSonda = 0.25;

    /// `aulacast.local`, `aulacast-2.local`, `aulacast-3.local`...
    public static string Hostname(int attempt) => attempt <= 1 ? $"{BaseLabel}.local" : $"{BaseLabel}-{attempt}.local";

    public Action<string?>? OnHostnameChange { get; set; }
    /// Cria o canal para o IP da interface; os testes trocam por um falso.
    public Func<IPAddress, ITransporteMdns> CriarTransporte { get; set; } = ip => new TransporteMdnsUdp(ip);
    /// Agenda uma ação depois de `segundos` (fora de qualquer trava); os testes trocam.
    public Action<double, Action> Agendar { get; set; } = (s, a) =>
        _ = Task.Delay(TimeSpan.FromSeconds(s)).ContinueWith(_ => a(), TaskScheduler.Default);

    private enum Estado { Parado, Sondando, Confirmado }

    private readonly object trava = new();
    private ITransporteMdns? transporte;
    private IPAddress? ip;
    private int tentativa = 1, geracao, sondasEnviadas;
    private Estado estado = Estado.Parado;
    public string NomeAtual { get { lock (trava) return Hostname(tentativa); } }

    /// Registra o nome apontando para `ip`. Sem efeito se já estiver ativo; loopback não é registrado.
    public void Start(string ip)
    {
        Action? aviso = null;
        lock (trava)
        {
            if (transporte != null) return;
            if (!IPAddress.TryParse(ip, out var endereco) || IPAddress.IsLoopback(endereco) || endereco.AddressFamily != AddressFamily.InterNetwork)
            {
                aviso = () => OnHostnameChange?.Invoke(null);
            }
            else
            {
                try { transporte = CriarTransporte(endereco); }
                catch { aviso = () => OnHostnameChange?.Invoke(null); }
                if (transporte != null)
                {
                    this.ip = endereco;
                    transporte.AoReceber = Receber;
                    tentativa = 1;
                    aviso = Registrar();
                }
            }
        }
        aviso?.Invoke();
    }

    /// Retira o nome da rede (TTL 0) e libera o canal. Sem efeito se já estiver parado.
    public void Stop()
    {
        lock (trava)
        {
            if (transporte == null) return;
            if (estado == Estado.Confirmado) TentarEnviar(Pacotes.Resposta(Hostname(tentativa), ip!, 0));
            Desmontar();
        }
        OnHostnameChange?.Invoke(null);
    }

    public void Dispose() => Stop();

    private void Desmontar()
    {
        geracao++;
        estado = Estado.Parado;
        try { transporte?.Dispose(); } catch { }
        transporte = null;
    }

    /// Começa a sondar o nome da tentativa atual. Chamado com a trava.
    private Action? Registrar()
    {
        geracao++;
        estado = Estado.Sondando;
        sondasEnviadas = 0;
        return Sondar(geracao);
    }

    private Action? Sondar(int g)
    {
        if (g != geracao || estado != Estado.Sondando) return null;
        if (sondasEnviadas == 3)
        {
            // Ninguém reclamou o nome: é nosso. Anuncia duas vezes, com 1 s entre elas.
            estado = Estado.Confirmado;
            var nome = Hostname(tentativa);
            TentarEnviar(Pacotes.Resposta(nome, ip!, Ttl));
            Agendar(1, () => { lock (trava) if (g == geracao && estado == Estado.Confirmado) TentarEnviar(Pacotes.Resposta(nome, ip!, Ttl)); });
            return () => OnHostnameChange?.Invoke(nome);
        }
        sondasEnviadas++;
        TentarEnviar(Pacotes.Sonda(Hostname(tentativa), ip!));
        Agendar(IntervaloDaSonda, () =>
        {
            Action? aviso;
            lock (trava) aviso = Sondar(g);
            aviso?.Invoke();
        });
        return null;
    }

    private void TentarEnviar(byte[] pacote)
    {
        try { transporte?.Enviar(pacote); } catch { /* rede caiu: a próxima volta tenta de novo */ }
    }

    private void Receber(byte[] dados, IPAddress origem)
    {
        Action? aviso = null;
        lock (trava)
        {
            if (transporte == null || ip == null || origem.Equals(ip)) return;
            var msg = Pacotes.Ler(dados);
            if (msg == null) return;
            var nome = Hostname(tentativa);
            // Outro aparelho diz que o nome é dele (resposta, ou a sondagem simultânea de outro anfitrião).
            var conflito = msg.Registros.Any(r => r.Tipo == 1 && string.Equals(r.Nome, nome, StringComparison.OrdinalIgnoreCase)
                && !r.Dados.AsSpan().SequenceEqual(ip.GetAddressBytes()));
            if (conflito && estado != Estado.Parado)
            {
                var estavaConfirmado = estado == Estado.Confirmado;
                if (tentativa < MaxAttempts)
                {
                    tentativa++;
                    var registrar = Registrar();
                    aviso = () => { if (estavaConfirmado) OnHostnameChange?.Invoke(null); registrar?.Invoke(); };
                }
                else
                {
                    Desmontar();
                    aviso = () => OnHostnameChange?.Invoke(null);
                }
            }
            else if (!msg.EhResposta && estado == Estado.Confirmado
                && msg.Perguntas.Any(p => (p.Tipo == 1 || p.Tipo == 255) && string.Equals(p.Nome, nome, StringComparison.OrdinalIgnoreCase)))
            {
                TentarEnviar(Pacotes.Resposta(nome, ip, Ttl));
            }
        }
        aviso?.Invoke();
    }

    /// Montagem e leitura das mensagens DNS do mDNS (RFC 1035 e 6762).
    public static class Pacotes
    {
        public sealed record Pergunta(string Nome, ushort Tipo, bool QU);
        public sealed record Registro(string Nome, ushort Tipo, uint Ttl, byte[] Dados);
        public sealed record Mensagem(bool EhResposta, List<Pergunta> Perguntas, List<Registro> Registros);

        /// Pergunta "ANY aulacast.local" com resposta direta (QU) e o A record proposto na autoridade.
        public static byte[] Sonda(string nome, IPAddress ip)
        {
            var b = new List<byte>();
            Cabecalho(b, 0, 1, 0, 1);
            Nome(b, nome); U16(b, 255); U16(b, 0x8001);
            RegistroA(b, nome, ip, Ttl, false);
            return b.ToArray();
        }

        /// Resposta com o A record (cache-flush). TTL 0 retira o nome.
        public static byte[] Resposta(string nome, IPAddress ip, uint ttl)
        {
            var b = new List<byte>();
            Cabecalho(b, 0x8400, 0, 1, 0);
            RegistroA(b, nome, ip, ttl, true);
            return b.ToArray();
        }

        /// Pergunta comum (QM) por um A record, como um navegador faria.
        public static byte[] PerguntaA(string nome)
        {
            var b = new List<byte>();
            Cabecalho(b, 0, 1, 0, 0);
            Nome(b, nome); U16(b, 1); U16(b, 1);
            return b.ToArray();
        }

        private static void Cabecalho(List<byte> b, ushort flags, ushort qd, ushort an, ushort ns)
        {
            U16(b, 0); U16(b, flags); U16(b, qd); U16(b, an); U16(b, ns); U16(b, 0);
        }

        private static void RegistroA(List<byte> b, string nome, IPAddress ip, uint ttl, bool flush)
        {
            Nome(b, nome); U16(b, 1); U16(b, (ushort)(flush ? 0x8001 : 0x0001));
            U16(b, (ushort)(ttl >> 16)); U16(b, (ushort)ttl);
            U16(b, 4); b.AddRange(ip.GetAddressBytes());
        }

        private static void Nome(List<byte> b, string nome)
        {
            foreach (var rotulo in nome.TrimEnd('.').Split('.'))
            {
                var bytes = Encoding.UTF8.GetBytes(rotulo);
                b.Add((byte)bytes.Length);
                b.AddRange(bytes);
            }
            b.Add(0);
        }

        private static void U16(List<byte> b, ushort v) { b.Add((byte)(v >> 8)); b.Add((byte)v); }

        /// Lê uma mensagem; `null` se ela vier truncada ou malformada.
        public static Mensagem? Ler(byte[] d)
        {
            try
            {
                if (d.Length < 12) return null;
                var flags = Le16(d, 2);
                int qd = Le16(d, 4), an = Le16(d, 6), ns = Le16(d, 8), ar = Le16(d, 10);
                var pos = 12;
                var perguntas = new List<Pergunta>();
                for (var i = 0; i < qd; i++)
                {
                    var nome = LerNome(d, ref pos);
                    var tipo = Le16(d, pos); var classe = Le16(d, pos + 2);
                    pos += 4;
                    perguntas.Add(new Pergunta(nome, tipo, (classe & 0x8000) != 0));
                }
                var registros = new List<Registro>();
                for (var i = 0; i < an + ns + ar; i++)
                {
                    var nome = LerNome(d, ref pos);
                    var tipo = Le16(d, pos);
                    var ttl = (uint)(Le16(d, pos + 4) << 16 | Le16(d, pos + 6));
                    var tamanho = Le16(d, pos + 8);
                    pos += 10;
                    if (pos + tamanho > d.Length) return null;
                    registros.Add(new Registro(nome, tipo, ttl, d[pos..(pos + tamanho)]));
                    pos += tamanho;
                }
                return new Mensagem((flags & 0x8000) != 0, perguntas, registros);
            }
            catch (IndexOutOfRangeException) { return null; }
            catch (ArgumentOutOfRangeException) { return null; }
        }

        private static ushort Le16(byte[] d, int p) => (ushort)(d[p] << 8 | d[p + 1]);

        private static string LerNome(byte[] d, ref int pos)
        {
            var rotulos = new List<string>();
            var p = pos;
            var saltou = false;
            for (var saltos = 0; saltos < 32; saltos++)
            {
                var n = d[p];
                if (n == 0) { if (!saltou) pos = p + 1; return string.Join('.', rotulos); }
                if ((n & 0xC0) == 0xC0)
                {
                    var alvo = (n & 0x3F) << 8 | d[p + 1];
                    if (!saltou) pos = p + 2;
                    saltou = true;
                    p = alvo;
                    continue;
                }
                rotulos.Add(Encoding.UTF8.GetString(d, p + 1, n));
                p += n + 1;
            }
            throw new IndexOutOfRangeException();
        }
    }
}

/// O canal real: UDP 5353 compartilhado (o Windows e os navegadores também escutam nele), no grupo
/// 224.0.0.251, saindo pela interface do IP da aula.
public sealed class TransporteMdnsUdp : ITransporteMdns
{
    private static readonly IPEndPoint Grupo = new(IPAddress.Parse("224.0.0.251"), 5353);
    private readonly UdpClient udp;
    private readonly CancellationTokenSource fim = new();
    public Action<byte[], IPAddress>? AoReceber { get; set; }

    public TransporteMdnsUdp(IPAddress local)
    {
        udp = new UdpClient(AddressFamily.InterNetwork);
        udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
        udp.Client.Bind(new IPEndPoint(IPAddress.Any, 5353));
        udp.JoinMulticastGroup(Grupo.Address, local);
        udp.Client.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastInterface, local.GetAddressBytes());
        udp.Client.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastTimeToLive, 255);
        _ = Ouvir();
    }

    private async Task Ouvir()
    {
        while (!fim.IsCancellationRequested)
        {
            try
            {
                var r = await udp.ReceiveAsync(fim.Token);
                AoReceber?.Invoke(r.Buffer, r.RemoteEndPoint.Address);
            }
            catch (OperationCanceledException) { return; }
            catch (ObjectDisposedException) { return; }
            catch (SocketException) { /* pacote ruim ou interface caiu: segue ouvindo */ }
        }
    }

    public void Enviar(byte[] pacote) => udp.Send(pacote, pacote.Length, Grupo);

    public void Dispose()
    {
        fim.Cancel();
        udp.Dispose();
    }
}
