using System.Text;
using AulaCast.Core;
using Xunit;

namespace AulaCast.Core.Tests;

/// Seções 34 e 35 do Swift: empacotador fMP4.
public class FMP4Tests
{
    private static H264AccessUnit Unidade(bool chave, double segundos, byte sps = 0x1F)
    {
        var d = new List<byte>();
        if (chave)
        {
            d.AddRange(new byte[] { 0, 0, 0, 1, 0x67, 0x42, 0x00, sps, 0x11, 0x11 });
            d.AddRange(new byte[] { 0, 0, 0, 1, 0x68, 0xCE, 0x3C, 0x80 });
            d.AddRange(new byte[] { 0, 0, 0, 1, 0x65, 0x88 }.Concat(Enumerable.Repeat((byte)0x11, 64)));
        }
        else d.AddRange(new byte[] { 0, 0, 0, 1, 0x41, 0x9A }.Concat(Enumerable.Repeat((byte)0x11, 32)));
        // CMTime(seconds:, preferredTimescale: 600)
        var tempo = TimeSpan.FromTicks((long)Math.Round(Math.Round(segundos * 600) / 600 * TimeSpan.TicksPerSecond));
        return new H264AccessUnit(d.ToArray(), tempo, chave, 1920, 1080);
    }

    private static int Achar(byte[] d, string caixa) => d.AsSpan().IndexOf(Encoding.ASCII.GetBytes(caixa));
    private static ulong BE(byte[] d, int i, int n) { ulong v = 0; for (int k = 0; k < n; k++) v = (v << 8) | d[i + k]; return v; }
    private static ulong Duracao(byte[] d) => BE(d, Achar(d, "trun") + 4 + 12, 4);
    private static ulong Tfdt(byte[] d) => BE(d, Achar(d, "tfdt") + 4 + 4, 8);

    private static (FMP4Packager, List<(byte[] Data, bool Init, bool Chave)>) Montar()
    {
        var p = new FMP4Packager();
        var l = new List<(byte[], bool, bool)>();
        p.OutputReceiver = (d, i, k) => l.Add((d, i, k));
        return (p, l);
    }

    [Fact]
    public void InitEFragmentos()
    {
        var (p, l) = Montar();
        p.DidReceiveAccessUnit(Unidade(false, 0)); // antes do quadro-chave: nada
        Assert.Empty(l);
        p.DidReceiveAccessUnit(Unidade(true, 0));
        p.DidReceiveAccessUnit(Unidade(false, 1.0 / 30));
        Assert.True(l[0].Init);
        Assert.Equal("ftyp", Encoding.ASCII.GetString(l[0].Data, 4, 4));
        Assert.True(Achar(l[0].Data, "moov") > 0);
        Assert.True(Achar(l[0].Data, "avcC") > 0);
        Assert.Equal((ulong)l[0].Data.Length, BE(l[0].Data, 0, 4) + BE(l[0].Data, (int)BE(l[0].Data, 0, 4), 4));
        var f = l[1].Data;
        Assert.Equal("moof", Encoding.ASCII.GetString(f, 4, 4));
        var moof = (int)BE(f, 0, 4);
        Assert.Equal("mdat", Encoding.ASCII.GetString(f, moof + 4, 4));
        // data_offset aponta para o começo da amostra dentro do mdat.
        Assert.Equal((ulong)(moof + 8), BE(f, Achar(f, "trun") + 4 + 8, 4));
        // Amostra: NAL de imagem com prefixo de tamanho, sem SPS/PPS.
        Assert.Equal(66UL, BE(f, moof + 8, 4));
        Assert.Equal(0x65, f[moof + 12]);
        Assert.Equal(3000UL, Duracao(l[2].Data));
    }

    [Fact]
    public void DuracaoLimitadaELinhaDoTempoContinua()
    {
        var (p, l) = Montar();
        p.DidReceiveAccessUnit(Unidade(true, 0));
        p.DidReceiveAccessUnit(Unidade(false, 1.0 / 30));
        p.DidReceiveAccessUnit(Unidade(false, 30.1));
        p.DidReceiveAccessUnit(Unidade(false, 30.1 + 1.0 / 30));
        var midia = l.Where(x => !x.Init).Select(x => x.Data).ToList();
        Assert.Equal(4, midia.Count);
        var dur = midia.Select(Duracao).ToList();
        Assert.All(dur, d => Assert.InRange(d, 1UL, 6000UL));
        var bases = midia.Select(Tfdt).ToList();
        for (int i = 1; i < 4; i++) Assert.Equal(bases[i - 1] + dur[i - 1], bases[i]);
    }

    [Fact]
    public void InitNovoSoQuandoMudaEDepoisDoReset()
    {
        var (p, l) = Montar();
        int Inits() => l.Count(x => x.Init);
        var resets = 0;
        p.OnReset = () => resets++;
        p.DidReceiveAccessUnit(Unidade(true, 0));
        p.DidReceiveAccessUnit(Unidade(true, 2));
        Assert.Equal(1, Inits());
        p.DidReceiveAccessUnit(Unidade(true, 4, 0x28));
        Assert.Equal(2, Inits());
        p.Reset();
        Assert.Equal(1, resets);
        p.DidReceiveAccessUnit(Unidade(false, 5));
        Assert.Equal(2, Inits());
        p.DidReceiveAccessUnit(Unidade(true, 6, 0x28));
        Assert.Equal(3, Inits());
        Assert.False(l[^1].Init);
        Assert.True(l[^2].Init);
        Assert.Equal(1UL, BE(l[^1].Data, Achar(l[^1].Data, "mfhd") + 4 + 4, 4));
    }
}
