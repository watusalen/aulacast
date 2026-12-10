using System.Net;
using AulaCast.Core;
using Xunit;

namespace AulaCast.Core.Tests;

/// Seção 22 (tamanho da captura) e a parte do mDNS que não depende do sistema (MDNSHostnameService).
public sealed class VideoEMdnsTests
{
    [Fact]
    public void TamanhoDeSaidaIgualAoDoMac()
    {
        Assert.Equal((1660, 1080), Imagem.TamanhoDeSaida(2940, 1912, 1920, 1080));
        Assert.Equal((1400, 1064), Imagem.TamanhoDeSaida(1400, 1064, 1920, 1080));
        Assert.Equal((720, 1080), Imagem.TamanhoDeSaida(1600, 2400, 1920, 1080));
        Assert.Equal((1280, 720), Imagem.TamanhoDeSaida(3840, 2160, 1280, 720));
        Assert.Equal((1920, 1080), Imagem.TamanhoDeSaida(1, 1, 1920, 1080));
        Assert.Equal((1000, 562), Imagem.TamanhoDeSaida(1001, 563, 1920, 1080));
    }

    private static ImagemBGRA Lisa(int w, int h, byte b, byte g, byte r)
    {
        var img = ImagemBGRA.Vazia(w, h);
        for (var i = 0; i < w * h; i++) { img.Pixels[i * 4] = b; img.Pixels[i * 4 + 1] = g; img.Pixels[i * 4 + 2] = r; img.Pixels[i * 4 + 3] = 255; }
        return img;
    }

    [Fact]
    public void RedimensionarPreservaCorEMedia()
    {
        var lisa = Imagem.Redimensionar(Lisa(30, 20, 10, 200, 90), 12, 8);
        Assert.Equal(12 * 8 * 4, lisa.Pixels.Length);
        Assert.All(Enumerable.Range(0, 12 * 8), i => Assert.Equal(new byte[] { 10, 200, 90, 255 }, lisa.Pixels[(i * 4)..(i * 4 + 4)]));

        // Xadrez de 1 pixel reduzido à metade vira cinza médio (filtro de área, sem serrilhado).
        var xadrez = ImagemBGRA.Vazia(8, 8);
        for (var y = 0; y < 8; y++) for (var x = 0; x < 8; x++)
        {
            var v = (byte)((x + y) % 2 == 0 ? 255 : 0);
            var o = (y * 8 + x) * 4;
            xadrez.Pixels[o] = v; xadrez.Pixels[o + 1] = v; xadrez.Pixels[o + 2] = v; xadrez.Pixels[o + 3] = 255;
        }
        var metade = Imagem.Redimensionar(xadrez, 4, 4);
        Assert.All(Enumerable.Range(0, 16), i => Assert.InRange(metade.Pixels[i * 4], 127, 128));

        // Fator não inteiro (3 -> 2) mantém a soma da luz.
        var faixa = ImagemBGRA.Vazia(3, 1);
        faixa.Pixels[0] = 0; faixa.Pixels[4] = 90; faixa.Pixels[8] = 180;
        var dois = Imagem.Redimensionar(faixa, 2, 1);
        Assert.Equal(30, dois.Pixels[0]);
        Assert.Equal(150, dois.Pixels[4]);

        // Mesmo tamanho: nada a fazer.
        var igual = Lisa(4, 4, 1, 2, 3);
        Assert.Same(igual, Imagem.Redimensionar(igual, 4, 4));
        Assert.Equal(new byte[] { 1, 2, 3, 255 }, Imagem.Redimensionar(igual, 8, 8).Pixels[..4]);
    }

    [Fact]
    public void NV12EmBT709FaixaLimitada()
    {
        var branco = Imagem.ParaNV12(Lisa(4, 2, 255, 255, 255));
        Assert.Equal(4 * 2 * 3 / 2, branco.Length);
        Assert.All(branco[..8], y => Assert.Equal(235, y));
        Assert.All(branco[8..], c => Assert.Equal(128, c));
        var preto = Imagem.ParaNV12(Lisa(2, 2, 0, 0, 0));
        Assert.Equal(new byte[] { 16, 16, 16, 16, 128, 128 }, preto);
        var vermelho = Imagem.ParaNV12(Lisa(2, 2, 0, 0, 255));
        Assert.Equal(63, vermelho[0]);   // 16 + 0.1826 * 255
        Assert.InRange(vermelho[4], 101, 103);   // U = 128 - 0.1006 * 255
        Assert.InRange(vermelho[5], 239, 241);   // V = 128 + 0.4392 * 255
    }

    [Fact]
    public void TaparPintaSoDentroDaImagem()
    {
        var img = Lisa(4, 4, 200, 200, 200);
        Imagem.Tapar(img, new[] { (2, 2, 10, 10), (-5, -5, 6, 6) });
        Assert.Equal(0, img.Pixels[(0 * 4 + 0) * 4]);
        Assert.Equal(200, img.Pixels[(0 * 4 + 1) * 4]);
        Assert.Equal(0, img.Pixels[(3 * 4 + 3) * 4]);
        Assert.Equal(200, img.Pixels[(1 * 4 + 2) * 4]);
    }

    // MARK: mDNS

    private sealed class TransporteFalso : ITransporteMdns
    {
        public List<byte[]> Enviados = new();
        public Action<byte[], IPAddress>? AoReceber { get; set; }
        public bool Fechado;
        public void Enviar(byte[] pacote) => Enviados.Add(pacote);
        public void Dispose() => Fechado = true;
    }

    private static (MdnsHostnameService S, TransporteFalso T, List<Action> Fila, List<string?> Nomes) Montar()
    {
        var t = new TransporteFalso();
        var fila = new List<Action>();
        var nomes = new List<string?>();
        var s = new MdnsHostnameService { CriarTransporte = _ => t, Agendar = (_, a) => fila.Add(a) };
        s.OnHostnameChange = n => nomes.Add(n);
        return (s, t, fila, nomes);
    }

    private static void Rodar(List<Action> fila, int vezes)
    {
        for (var i = 0; i < vezes && fila.Count > 0; i++) { var a = fila[0]; fila.RemoveAt(0); a(); }
    }

    [Fact]
    public void NomesDasTentativas()
    {
        Assert.Equal("aulacast.local", MdnsHostnameService.Hostname(1));
        Assert.Equal("aulacast-2.local", MdnsHostnameService.Hostname(2));
        Assert.Equal("aulacast-3.local", MdnsHostnameService.Hostname(3));
    }

    [Fact]
    public void PacotesSaoLidosDeVolta()
    {
        var ip = IPAddress.Parse("192.168.1.10");
        var sonda = MdnsHostnameService.Pacotes.Ler(MdnsHostnameService.Pacotes.Sonda("aulacast.local", ip))!;
        Assert.False(sonda.EhResposta);
        Assert.Equal(new MdnsHostnameService.Pacotes.Pergunta("aulacast.local", 255, true), sonda.Perguntas.Single());
        Assert.Equal(new byte[] { 192, 168, 1, 10 }, sonda.Registros.Single().Dados);
        var resposta = MdnsHostnameService.Pacotes.Ler(MdnsHostnameService.Pacotes.Resposta("aulacast-2.local", ip, 120))!;
        Assert.True(resposta.EhResposta);
        Assert.Equal(("aulacast-2.local", (ushort)1, 120u), (resposta.Registros[0].Nome, resposta.Registros[0].Tipo, resposta.Registros[0].Ttl));
        Assert.Null(MdnsHostnameService.Pacotes.Ler(new byte[] { 0, 0, 0x84, 0, 0, 0, 0, 1 }));
        Assert.Null(MdnsHostnameService.Pacotes.Ler(new byte[] { 0, 0, 0x84, 0, 0, 0, 0, 1, 0, 0, 0, 0, 0xC0 }));

        // Nome comprimido (ponteiro para o da pergunta), como outros respondedores mandam.
        var comprimido = new List<byte> { 0, 0, 0x84, 0, 0, 1, 0, 1, 0, 0, 0, 0 };
        comprimido.AddRange(new byte[] { 8 }); comprimido.AddRange("aulacast"u8.ToArray());
        comprimido.AddRange(new byte[] { 5 }); comprimido.AddRange("local"u8.ToArray());
        comprimido.AddRange(new byte[] { 0, 0, 1, 0, 1, 0xC0, 12, 0, 1, 0x80, 1, 0, 0, 0, 120, 0, 4, 10, 0, 0, 9 });
        var lida = MdnsHostnameService.Pacotes.Ler(comprimido.ToArray())!;
        Assert.Equal("aulacast.local", lida.Registros[0].Nome);
    }

    [Fact]
    public void SondaTresVezesAnunciaEConfirma()
    {
        var (s, t, fila, nomes) = Montar();
        s.Start("192.168.1.10");
        Assert.Single(t.Enviados);
        Rodar(fila, 2);
        Assert.Equal(3, t.Enviados.Count);
        Assert.Empty(nomes);
        Rodar(fila, 1);
        Assert.Equal(new string?[] { "aulacast.local" }, nomes);
        var anuncio = MdnsHostnameService.Pacotes.Ler(t.Enviados[^1])!;
        Assert.True(anuncio.EhResposta);
        Rodar(fila, 1);
        Assert.Equal(5, t.Enviados.Count);   // segundo anúncio

        // Responde a quem pergunta pelo nome; ignora o próprio eco e perguntas por outros nomes.
        t.AoReceber!(MdnsHostnameService.Pacotes.PerguntaA("AulaCast.local"), IPAddress.Parse("192.168.1.50"));
        Assert.Equal(6, t.Enviados.Count);
        t.AoReceber!(MdnsHostnameService.Pacotes.PerguntaA("outro.local"), IPAddress.Parse("192.168.1.50"));
        t.AoReceber!(MdnsHostnameService.Pacotes.Resposta("aulacast.local", IPAddress.Parse("192.168.1.10"), 120), IPAddress.Parse("192.168.1.10"));
        Assert.Equal(6, t.Enviados.Count);
        Assert.Single(nomes);

        s.Stop();
        Assert.True(t.Fechado);
        Assert.Equal(0u, MdnsHostnameService.Pacotes.Ler(t.Enviados[^1])!.Registros[0].Ttl);
        Assert.Null(nomes[^1]);
    }

    [Fact]
    public void ConflitoNaSondagemTentaONomeSeguinte()
    {
        var (s, t, fila, nomes) = Montar();
        s.Start("192.168.1.10");
        t.AoReceber!(MdnsHostnameService.Pacotes.Resposta("aulacast.local", IPAddress.Parse("192.168.1.77"), 120), IPAddress.Parse("192.168.1.77"));
        Assert.Equal("aulacast-2.local", s.NomeAtual);
        Assert.Empty(nomes);
        Rodar(fila, 10);
        Assert.Equal(new string?[] { "aulacast-2.local" }, nomes);
        Assert.Equal("aulacast-2.local", MdnsHostnameService.Pacotes.Ler(t.Enviados[^1])!.Registros[0].Nome);

        // Conflito tardio (outro anfitrião ganhou o nome): retira e procura outro.
        t.AoReceber!(MdnsHostnameService.Pacotes.Resposta("aulacast-2.local", IPAddress.Parse("192.168.1.78"), 120), IPAddress.Parse("192.168.1.78"));
        Assert.Null(nomes[^1]);
        Rodar(fila, 10);
        Assert.Equal("aulacast-3.local", nomes[^1]);
    }

    [Fact]
    public void LoopbackNaoRegistraEDesisteDepoisDoLimite()
    {
        var (s, t, _, nomes) = Montar();
        s.Start("127.0.0.1");
        Assert.Empty(t.Enviados);
        Assert.Equal(new string?[] { null }, nomes);

        var (s2, t2, _, nomes2) = Montar();
        s2.Start("10.0.0.2");
        for (var i = 1; i <= MdnsHostnameService.MaxAttempts; i++)
            t2.AoReceber?.Invoke(MdnsHostnameService.Pacotes.Resposta(MdnsHostnameService.Hostname(i), IPAddress.Parse("10.0.0.9"), 120), IPAddress.Parse("10.0.0.9"));
        Assert.True(t2.Fechado);
        Assert.Equal(new string?[] { null }, nomes2);
    }
}
