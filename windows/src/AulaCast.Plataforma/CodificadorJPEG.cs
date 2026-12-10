using System.Runtime.InteropServices.WindowsRuntime;
using AulaCast.Core;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace AulaCast.Plataforma;

/// JPEG da rota MJPEG (`MJPEGFrameEncoder` do Mac): qualidade 0,6, sRGB, e quadro novo é descartado
/// enquanto o anterior ainda está sendo codificado (senão o atraso cresce sem parar).
public sealed class CodificadorJPEG : ICodificadorDeVideo
{
    private readonly double qualidade;
    private int ocupado;

    public CodificadorJPEG(double qualidade = 0.6) { this.qualidade = qualidade; }

    public Action<byte[], bool>? OutputReceiver { get; set; }

    public void Encode(QuadroDeTela quadro)
    {
        if (quadro.Superficie is not ImagemBGRA img) return;
        if (Interlocked.CompareExchange(ref ocupado, 1, 0) != 0) return;
        _ = Task.Run(async () =>
        {
            try
            {
                var jpeg = await Codificar(img, qualidade);
                OutputReceiver?.Invoke(jpeg, true);
            }
            catch { /* um quadro perdido não derruba a aula */ }
            finally { Volatile.Write(ref ocupado, 0); }
        });
    }

    public static async Task<byte[]> Codificar(ImagemBGRA img, double qualidade = 0.6)
    {
        var compacta = img.Stride == img.Largura * 4 ? img : Imagem.Redimensionar(img, img.Largura, img.Altura);
        using var fluxo = new InMemoryRandomAccessStream();
        var opcoes = new BitmapPropertySet { ["ImageQuality"] = new BitmapTypedValue(qualidade, Windows.Foundation.PropertyType.Single) };
        var codificador = await BitmapEncoder.CreateAsync(BitmapEncoder.JpegEncoderId, fluxo, opcoes);
        codificador.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore, (uint)compacta.Largura, (uint)compacta.Altura, 96, 96, compacta.Pixels);
        await codificador.FlushAsync();
        var bytes = new byte[fluxo.Size];
        fluxo.Seek(0);
        await fluxo.ReadAsync(bytes.AsBuffer(), (uint)bytes.Length, InputStreamOptions.None);
        return bytes;
    }
}
