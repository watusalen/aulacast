using System.Runtime.InteropServices;
using AulaCast.Core;
using Vortice.MediaFoundation;

namespace AulaCast.Plataforma;

/// Motor H.264 do Windows: o codificador de Media Foundation (MFT síncrono; em geral o de software
/// da Microsoft, presente em todo Windows com o Media Feature Pack). Perfil Baseline, sem B-frames,
/// baixa latência, taxa média com teto de picos e quadro-chave a cada 2 s, como o VideoToolbox do Mac.
public sealed class MotorMediaFoundation : IMotorH264
{
    private static readonly Guid MaxKeyframeSpacing = new("c16eb52b-73a1-476f-8d62-839d6a020652");
    private static readonly Guid RateControlMode = new("1c0608e9-370c-4710-8a58-cb6181c42423");
    private static readonly Guid MeanBitRate = new("f7222374-2144-4815-b550-a37f8e12ee52");
    private static readonly Guid MaxBitRate = new("9651eae4-39b9-4ebf-85ef-d7f444ec7465");
    private static readonly Guid GopSize = new("95f31b26-95a4-41aa-9303-246a7fc6eef1");
    private static readonly Guid LowLatency = new("9c27891a-ed7a-40e1-88e8-b22727a024ee");
    private static readonly Guid QualityVsSpeed = new("98332df8-03cd-476b-89fa-3f9e442dec9f");
    private static readonly Guid ForceKeyFrame = new("398c1b98-8353-475a-9ef2-8f265d260345");
    private static readonly Guid BPictureCount = new("8d390aac-dc5c-4200-b57f-814d04babab2");
    private const uint PeakConstrainedVBR = 2, PerfilBaseline = 66, Progressivo = 2;
    private const int ProvidesSamples = 0x100;

    [ComImport, Guid("901db4c7-31ce-41a2-85dc-8fa0bf41b8da"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ICodecAPI
    {
        [PreserveSig] int IsSupported(ref Guid api);
        [PreserveSig] int IsModifiable(ref Guid api);
        [PreserveSig] int GetParameterRange(ref Guid api, IntPtr min, IntPtr max, IntPtr passo);
        [PreserveSig] int GetParameterValues(ref Guid api, IntPtr valores, IntPtr quantos);
        [PreserveSig] int GetDefaultValue(ref Guid api, IntPtr valor);
        [PreserveSig] int GetValue(ref Guid api, IntPtr valor);
        [PreserveSig] int SetValue(ref Guid api, [In, MarshalAs(UnmanagedType.Struct)] ref object valor);
    }

    private static readonly Lazy<bool> iniciado = new(() => { MediaFactory.MFStartup(true); return true; });

    private IMFTransform? mft;
    private ICodecAPI? codec;
    private ConfiguracaoH264 config;

    /// Nomes dos codificadores H.264 que este Windows oferece (para a sonda do CI).
    public static List<string> Disponiveis()
    {
        _ = iniciado.Value;
        var nomes = new List<string>();
        foreach (var (ativador, hardware) in Enumerar(incluirHardware: true))
        {
            string nome;
            try { nome = ativador.GetString(TransformAttributeKeys.MftFriendlyNameAttribute); } catch { nome = "?"; }
            nomes.Add(hardware ? nome + " (hardware)" : nome);
        }
        return nomes;
    }

    private static IEnumerable<(IMFActivate Ativador, bool Hardware)> Enumerar(bool incluirHardware)
    {
        var entrada = new RegisterTypeInfo { GuidMajorType = MediaTypeGuids.Video, GuidSubtype = VideoFormatGuids.NV12 };
        var saida = new RegisterTypeInfo { GuidMajorType = MediaTypeGuids.Video, GuidSubtype = VideoFormatGuids.H264 };
        foreach (var a in MediaFactory.MFTEnumEx(TransformCategoryGuids.VideoEncoder, (uint)(EnumFlag.EnumFlagSyncmft | EnumFlag.EnumFlagSortandfilter), entrada, saida))
            yield return (a, false);
        if (!incluirHardware) yield break;
        foreach (var a in MediaFactory.MFTEnumEx(TransformCategoryGuids.VideoEncoder, (uint)(EnumFlag.EnumFlagHardware | EnumFlag.EnumFlagSortandfilter), entrada, saida))
            yield return (a, true);
    }

    public void Abrir(ConfiguracaoH264 c)
    {
        _ = iniciado.Value;
        config = c;
        Exception? ultimoErro = null;
        foreach (var (ativador, _) in Enumerar(incluirHardware: false))
        {
            try
            {
                var t = ativador.ActivateObject<IMFTransform>();
                Configurar(t, c);
                mft = t;
                return;
            }
            catch (Exception e) { ultimoErro = e; }
        }
        throw new InvalidOperationException("Nenhum codificador H.264 disponível", ultimoErro);
    }

    private void Configurar(IMFTransform t, ConfiguracaoH264 c)
    {
        codec = Marshal.GetObjectForIUnknown(t.NativePointer) as ICodecAPI;
        // Antes dos tipos: algumas propriedades só valem antes de o codificador se preparar.
        Definir(RateControlMode, PeakConstrainedVBR);
        Definir(LowLatency, true);
        Definir(BPictureCount, 0u);
        Definir(QualityVsSpeed, 30u);   // mais velocidade que qualidade: é tempo real

        var saida = MediaFactory.MFCreateMediaType();
        saida.Set(MediaTypeAttributeKeys.MajorType, MediaTypeGuids.Video);
        saida.Set(MediaTypeAttributeKeys.Subtype, VideoFormatGuids.H264);
        saida.Set(MediaTypeAttributeKeys.AvgBitrate, (uint)c.TaxaMediaBps);
        saida.Set(MediaTypeAttributeKeys.FrameSize, Par(c.Largura, c.Altura));
        saida.Set(MediaTypeAttributeKeys.FrameRate, Par(c.Fps, 1));
        saida.Set(MediaTypeAttributeKeys.PixelAspectRatio, Par(1, 1));
        saida.Set(MediaTypeAttributeKeys.InterlaceMode, Progressivo);
        saida.Set(MediaTypeAttributeKeys.Mpeg2Profile, PerfilBaseline);
        saida.Set(MaxKeyframeSpacing, (uint)c.IntervaloChaveQuadros);
        t.SetOutputType(0, saida, 0);

        var entrada = MediaFactory.MFCreateMediaType();
        entrada.Set(MediaTypeAttributeKeys.MajorType, MediaTypeGuids.Video);
        entrada.Set(MediaTypeAttributeKeys.Subtype, VideoFormatGuids.NV12);
        entrada.Set(MediaTypeAttributeKeys.FrameSize, Par(c.Largura, c.Altura));
        entrada.Set(MediaTypeAttributeKeys.FrameRate, Par(c.Fps, 1));
        entrada.Set(MediaTypeAttributeKeys.PixelAspectRatio, Par(1, 1));
        entrada.Set(MediaTypeAttributeKeys.InterlaceMode, Progressivo);
        t.SetInputType(0, entrada, 0);

        AplicarTaxa(c);
        t.ProcessMessage(TMessageType.MessageNotifyBeginStreaming, UIntPtr.Zero);
        t.ProcessMessage(TMessageType.MessageNotifyStartOfStream, UIntPtr.Zero);
    }

    public void AtualizarTaxa(ConfiguracaoH264 c)
    {
        config = config with { Fps = c.Fps, TaxaMediaBps = c.TaxaMediaBps, TetoEmBytes = c.TetoEmBytes, IntervaloChaveQuadros = c.IntervaloChaveQuadros };
        AplicarTaxa(config);
    }

    private void AplicarTaxa(ConfiguracaoH264 c)
    {
        Definir(MeanBitRate, (uint)c.TaxaMediaBps);
        Definir(MaxBitRate, (uint)Math.Max(c.TaxaMediaBps, c.TetoEmBytes * 8));
        Definir(GopSize, (uint)c.IntervaloChaveQuadros);
    }

    /// Nem todo codificador aceita tudo; o que ele recusa fica no padrão dele.
    private void Definir(Guid api, object valor)
    {
        if (codec == null) return;
        try { codec.SetValue(ref api, ref valor); } catch { }
    }

    public IReadOnlyList<SaidaH264> Codificar(byte[] nv12, TimeSpan tempo, bool forcarChave)
    {
        var t = mft ?? throw new InvalidOperationException("Codificador fechado");
        if (forcarChave) Definir(ForceKeyFrame, 1u);

        using var buffer = MediaFactory.MFCreateMemoryBuffer(nv12.Length);
        buffer.Lock(out var ptr, out _, out _);
        Marshal.Copy(nv12, 0, ptr, nv12.Length);
        buffer.Unlock();
        buffer.CurrentLength = nv12.Length;
        using var amostra = MediaFactory.MFCreateSample();
        amostra.AddBuffer(buffer);
        amostra.SampleTime = tempo.Ticks;   // unidades de 100 ns, as mesmas do TimeSpan
        amostra.SampleDuration = TimeSpan.TicksPerSecond / Math.Max(1, config.Fps);
        t.ProcessInput(0, amostra, 0);
        return Drenar(t);
    }

    private List<SaidaH264> Drenar(IMFTransform t)
    {
        var saidas = new List<SaidaH264>();
        for (var volta = 0; volta < 16; volta++)
        {
            var info = t.GetOutputStreamInfo(0);
            IMFSample? nossa = null;
            if ((info.Flags & ProvidesSamples) == 0)
            {
                nossa = MediaFactory.MFCreateSample();
                using var b = MediaFactory.MFCreateMemoryBuffer(Math.Max(info.Size, config.Largura * config.Altura * 3 / 2));
                nossa.AddBuffer(b);
            }
            var dados = new OutputDataBuffer { StreamID = 0, Sample = nossa! };
            var r = t.ProcessOutput(ProcessOutputFlags.None, 1, ref dados, out _);
            try
            {
                if (r == ResultCode.TransformNeedMoreInput) break;
                if (r == ResultCode.TransformStreamChange)
                {
                    t.SetOutputType(0, t.GetOutputAvailableType(0, 0), 0);
                    continue;
                }
                r.CheckError();
                if (dados.Sample is { } s) saidas.Add(Ler(t, s));
            }
            finally
            {
                // O Vortice devolve a amostra num objeto C# novo, mesmo quando ela é a nossa: comparar o
                // ponteiro nativo, senão a mesma amostra é liberada duas vezes e a memória se corrompe.
                if (dados.Sample != null && (nossa == null || dados.Sample.NativePointer != nossa.NativePointer)) dados.Sample.Dispose();
                nossa?.Dispose();
                dados.Events?.Dispose();
            }
        }
        return saidas;
    }

    private SaidaH264 Ler(IMFTransform t, IMFSample s)
    {
        using var contiguo = s.ConvertToContiguousBuffer();
        contiguo.Lock(out var ptr, out _, out var tamanho);
        var bytes = new byte[tamanho];
        Marshal.Copy(ptr, bytes, 0, tamanho);
        contiguo.Unlock();

        var chave = false;
        try { chave = s.GetUInt32(SampleAttributeKeys.CleanPoint) != 0; } catch { }
        chave |= TemNal(bytes, 5);
        if (chave && !TemNal(bytes, 7))
        {
            // Alguns codificadores só põem SPS/PPS no tipo de saída; o empacotador precisa deles no IDR.
            try
            {
                using var tipo = t.GetOutputCurrentType(0);
                var cabecalho = tipo.GetBlob(MediaTypeAttributeKeys.MpegSequenceHeader);
                if (cabecalho is { Length: > 0 }) bytes = cabecalho.Concat(bytes).ToArray();
            }
            catch { }
        }
        return new SaidaH264(bytes, chave, TimeSpan.FromTicks(s.SampleTime));
    }

    /// Há um NAL deste tipo no Annex B?
    public static bool TemNal(byte[] annexB, int tipo)
    {
        for (var i = 0; i + 3 < annexB.Length; i++)
        {
            if (annexB[i] != 0 || annexB[i + 1] != 0) continue;
            var inicio = annexB[i + 2] == 1 ? i + 3 : annexB[i + 2] == 0 && annexB[i + 3] == 1 ? i + 4 : -1;
            if (inicio < 0 || inicio >= annexB.Length) continue;
            if ((annexB[inicio] & 0x1F) == tipo) return true;
            i = inicio;
        }
        return false;
    }

    private static ulong Par(int alto, int baixo) => ((ulong)(uint)alto << 32) | (uint)baixo;

    public void Dispose()
    {
        try { mft?.ProcessMessage(TMessageType.MessageNotifyEndStreaming, UIntPtr.Zero); } catch { }
        if (codec != null) { try { Marshal.ReleaseComObject(codec); } catch { } }
        codec = null;
        mft?.Dispose();
        mft = null;
    }
}
