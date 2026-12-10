using System.Buffers.Binary;
using System.Text;

namespace AulaCast.Core;

/// Um quadro H.264 codificado em Annex-B (start codes de 4 bytes), como o codificador entrega.
/// `Tempo`: instante de apresentação (nulo = inválido).
public sealed record H264AccessUnit(byte[] Data, TimeSpan? Tempo, bool IsKeyFrame, int Width, int Height, int FramesPerSecond = 30);

/// Empacotador ISO-BMFF (fMP4) mínimo, uma faixa H.264 sem áudio (`FMP4Packager`). Padrão "moov
/// vazio": tudo o que importa vem nos `moof`/`mdat`.
public sealed class FMP4Packager
{
    /// Recebe (dados, é init, é quadro-chave).
    public Action<byte[], bool, bool>? OutputReceiver { get; set; }
    /// Chamado ao fim de `Reset()`, fora da trava (o codificador solta o quadro retido).
    public Action? OnReset { get; set; }

    private const int MediaTimescale = 90_000;
    private const uint TrackID = 1;
    private const long MaxPeriodosPorAmostra = 2;
    private static uint DuracaoNominal(int fps) => (uint)(MediaTimescale / Math.Max(1, Math.Min(fps, 240)));

    private readonly object trava = new();
    private byte[]? sps, pps;
    private int largura, altura;
    private uint sequenceNumber;
    private ulong baseMediaDecodeTime;
    private TimeSpan? tempoAnterior;

    /// Esquece SPS, resolução e relógio: a próxima sessão emite um segmento de inicialização novo.
    public void Reset()
    {
        lock (trava)
        {
            sps = null; pps = null; largura = 0; altura = 0;
            ReiniciarRelogio();
        }
        OnReset?.Invoke();
    }

    private void ReiniciarRelogio()
    {
        sequenceNumber = 0;
        baseMediaDecodeTime = 0;
        tempoAnterior = null;
    }

    public void DidReceiveAccessUnit(H264AccessUnit unit)
    {
        var nals = DividirEmNALs(unit.Data);
        lock (trava)
        {
            if (unit.IsKeyFrame)
            {
                byte[]? novoSPS = null, novoPPS = null;
                foreach (var nal in nals)
                {
                    if (nal.Length == 0) continue;
                    switch (nal[0] & 0x1F) { case 7: novoSPS = nal; break; case 8: novoPPS = nal; break; }
                }
                if (novoSPS is null || novoPPS is null) return;
                // Init novo só quando muda o que ele descreve (SPS, PPS ou resolução).
                bool precisa = sps is null || !sps.AsSpan().SequenceEqual(novoSPS) || pps is null || !pps.AsSpan().SequenceEqual(novoPPS)
                    || largura != unit.Width || altura != unit.Height;
                sps = novoSPS; pps = novoPPS; largura = unit.Width; altura = unit.Height;
                if (precisa)
                {
                    ReiniciarRelogio();
                    OutputReceiver?.Invoke(MontarInitSegment(), true, true);
                }
            }
            if (sps is null || pps is null) return;

            var amostra = MontarAmostra(nals);
            if (amostra.Length == 0) return;
            var duracao = DuracaoDoQuadro(unit.Tempo, unit.FramesPerSecond);
            OutputReceiver?.Invoke(MontarFragmento(amostra, duracao, unit.IsKeyFrame), false, unit.IsKeyFrame);
            sequenceNumber++;
            baseMediaDecodeTime += duracao;
            tempoAnterior = unit.Tempo;
        }
    }

    /// Intervalo desde o quadro anterior, entre 1 tick e 2 períodos nominais (tela parada não congela o player).
    private uint DuracaoDoQuadro(TimeSpan? tempo, int fps)
    {
        var nominal = DuracaoNominal(fps);
        if (tempoAnterior is not { } anterior || tempo is not { } atual) return nominal;
        // `CMTimeConvertScale` com arredondamento padrão (metade para longe do zero).
        var escalado = (long)Math.Round((atual - anterior).Ticks * (double)MediaTimescale / TimeSpan.TicksPerSecond, MidpointRounding.AwayFromZero);
        var teto = nominal * MaxPeriodosPorAmostra;
        return (uint)Math.Min(Math.Max(1, escalado), teto);
    }

    // MARK: NALs

    /// Separa o Annex-B em NALs sem o start code (sempre de 4 bytes, como o codificador produz).
    internal static List<byte[]> DividirEmNALs(byte[] data)
    {
        var inicios = new List<int>();
        for (int i = 0; i + 4 <= data.Length; i++)
            if (data[i] == 0 && data[i + 1] == 0 && data[i + 2] == 0 && data[i + 3] == 1) { inicios.Add(i + 4); i += 3; }
        var r = new List<byte[]>();
        for (int k = 0; k < inicios.Count; k++)
        {
            int inicio = inicios[k], fim = k + 1 < inicios.Count ? inicios[k + 1] - 4 : data.Length;
            if (fim > inicio) r.Add(data[inicio..fim]);
        }
        return r;
    }

    /// NALs de imagem (sem SPS/PPS) com prefixo de tamanho de 4 bytes, como o `mdat` exige.
    private static byte[] MontarAmostra(List<byte[]> nals)
    {
        var b = new Bytes();
        foreach (var nal in nals)
        {
            if (nal.Length == 0) continue;
            int tipo = nal[0] & 0x1F;
            if (tipo is 7 or 8) continue;
            b.U32((uint)nal.Length).Add(nal);
        }
        return b.ToArray();
    }

    // MARK: Caixas

    private sealed class Bytes
    {
        private readonly List<byte> l = new();
        public Bytes Add(params byte[] b) { l.AddRange(b); return this; }
        public Bytes Ascii(string s) => Add(Encoding.ASCII.GetBytes(s));
        public Bytes Zeros(int n) => Add(new byte[n]);
        public Bytes U16(ushort v) { var b = new byte[2]; BinaryPrimitives.WriteUInt16BigEndian(b, v); return Add(b); }
        public Bytes U32(uint v) { var b = new byte[4]; BinaryPrimitives.WriteUInt32BigEndian(b, v); return Add(b); }
        public Bytes U64(ulong v) { var b = new byte[8]; BinaryPrimitives.WriteUInt64BigEndian(b, v); return Add(b); }
        public Bytes I32(int v) => U32(unchecked((uint)v));
        public Bytes FullBox(byte versao, uint flags) => Add(versao, (byte)(flags >> 16), (byte)(flags >> 8), (byte)flags);
        public byte[] ToArray() => l.ToArray();
        public int Count => l.Count;
    }

    private static byte[] Box(string tipo, Bytes conteudo) => Box(tipo, conteudo.ToArray());
    private static byte[] Box(string tipo, byte[] conteudo) => new Bytes().U32((uint)(conteudo.Length + 8)).Ascii(tipo).Add(conteudo).ToArray();

    private static readonly int[] MatrizIdentidade = { 0x0001_0000, 0, 0, 0, 0x0001_0000, 0, 0, 0, 0x4000_0000 };

    private static byte[] MontarFtyp()
    {
        var c = new Bytes().Ascii("isom").U32(512);
        foreach (var m in new[] { "isom", "iso5", "avc1", "mp41" }) c.Ascii(m);
        return Box("ftyp", c);
    }

    private byte[] MontarAvcC()
    {
        if (sps is null || pps is null || sps.Length < 4) return Array.Empty<byte>();
        var c = new Bytes().Add(1, sps[1], sps[2], sps[3]).Add(0xFF, 0xE1)
            .U16((ushort)sps.Length).Add(sps).Add(1).U16((ushort)pps.Length).Add(pps);
        return Box("avcC", c);
    }

    private byte[] MontarAvc1()
    {
        var c = new Bytes().Zeros(6).U16(1).U16(0).U16(0).Zeros(12)
            .U16((ushort)largura).U16((ushort)altura).U32(0x0048_0000).U32(0x0048_0000).U32(0).U16(1)
            .Zeros(32).U16(0x0018).Add(0xFF, 0xFF).Add(MontarAvcC());
        return Box("avc1", c);
    }

    private static byte[] TabelaVazia(string tipo) => Box(tipo, new Bytes().FullBox(0, 0).U32(0));

    private byte[] MontarStbl()
    {
        var stsd = Box("stsd", new Bytes().FullBox(0, 0).U32(1).Add(MontarAvc1()));
        var stsz = Box("stsz", new Bytes().FullBox(0, 0).U32(0).U32(0));
        return Box("stbl", new Bytes().Add(stsd).Add(TabelaVazia("stts")).Add(TabelaVazia("stsc")).Add(stsz).Add(TabelaVazia("stco")));
    }

    private byte[] MontarMinf()
    {
        var vmhd = Box("vmhd", new Bytes().FullBox(0, 1).U16(0).Zeros(6));
        var url = Box("url ", new Bytes().FullBox(0, 1));
        var dinf = Box("dinf", Box("dref", new Bytes().FullBox(0, 0).U32(1).Add(url)));
        return Box("minf", new Bytes().Add(vmhd).Add(dinf).Add(MontarStbl()));
    }

    private byte[] MontarMdia()
    {
        var mdhd = Box("mdhd", new Bytes().FullBox(0, 0).U32(0).U32(0).U32(MediaTimescale).U32(0).U16(0x55C4).U16(0));
        var hdlr = Box("hdlr", new Bytes().FullBox(0, 0).U32(0).Ascii("vide").Zeros(12).Ascii("AulaCastVideoHandler\0"));
        return Box("mdia", new Bytes().Add(mdhd).Add(hdlr).Add(MontarMinf()));
    }

    private byte[] MontarTrak()
    {
        var t = new Bytes().FullBox(0, 0x000007).U32(0).U32(0).U32(TrackID).U32(0).U32(0).Zeros(8).U16(0).U16(0).U16(0).U16(0);
        foreach (var v in MatrizIdentidade) t.I32(v);
        t.U32((uint)largura << 16).U32((uint)altura << 16);
        return Box("trak", new Bytes().Add(Box("tkhd", t)).Add(MontarMdia()));
    }

    private static byte[] MontarMvhd()
    {
        var c = new Bytes().FullBox(0, 0).U32(0).U32(0).U32(1000).U32(0).U32(0x0001_0000).U16(0x0100).U16(0).Zeros(8);
        foreach (var v in MatrizIdentidade) c.I32(v);
        return Box("mvhd", c.Zeros(24).U32(2));
    }

    private static byte[] MontarMvex() =>
        Box("mvex", Box("trex", new Bytes().FullBox(0, 0).U32(TrackID).U32(1).U32(0).U32(0).U32(0)));

    private byte[] MontarInitSegment()
    {
        var moov = Box("moov", new Bytes().Add(MontarMvhd()).Add(MontarTrak()).Add(MontarMvex()));
        return new Bytes().Add(MontarFtyp()).Add(moov).ToArray();
    }

    // MARK: Fragmento (moof + mdat)

    private static uint SampleFlags(bool chave) => chave ? 0x0200_0000u : 0x0101_0000u;

    private byte[] MontarFragmento(byte[] amostra, uint duracao, bool chave)
    {
        uint sequencia = sequenceNumber + 1;
        byte[] Moof(int dataOffset)
        {
            var tfhd = Box("tfhd", new Bytes().FullBox(0, 0x02_0000).U32(TrackID));
            var tfdt = Box("tfdt", new Bytes().FullBox(1, 0).U64(baseMediaDecodeTime));
            var trun = Box("trun", new Bytes().FullBox(0, 0x000001 | 0x000100 | 0x000200 | 0x000400)
                .U32(1).I32(dataOffset).U32(duracao).U32((uint)amostra.Length).U32(SampleFlags(chave)));
            var mfhd = Box("mfhd", new Bytes().FullBox(0, 0).U32(sequencia));
            return Box("moof", new Bytes().Add(mfhd).Add(Box("traf", new Bytes().Add(tfhd).Add(tfdt).Add(trun))));
        }
        var moof = Moof(Moof(0).Length + 8); // +8: cabeçalho do mdat
        return new Bytes().Add(moof).U32((uint)(amostra.Length + 8)).Ascii("mdat").Add(amostra).ToArray();
    }
}
