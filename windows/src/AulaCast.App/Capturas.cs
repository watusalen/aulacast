using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Graphics.Imaging;
using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Storage.Streams;

namespace AulaCast.App;

/// Modo do CI (`AulaCast.exe --capturas <pasta>`): abre cada tela com dados de exemplo, salva um PNG
/// por tela e fecha o app. As imagens vão como artefato do CI para comparar com o app de Mac.
internal static class Capturas
{
    public static async Task ExecutarAsync(string pasta)
    {
        Directory.CreateDirectory(pasta);
        var log = Path.Combine(pasta, "capturas.log");
        try
        {
            var janela = new MainWindow();
            janela.AppWindow.Resize(new Windows.Graphics.SizeInt32(1280, 800));
            janela.Activate();
            await Task.Delay(1500);
            await SalvarAsync(janela.Conteudo, Path.Combine(pasta, "MainWindow.png"));
            File.AppendAllText(log, "ok MainWindow\n");
            janela.Close();
        }
        catch (Exception e)
        {
            File.AppendAllText(log, "erro " + e + "\n");
            Environment.ExitCode = 1;
        }
        Application.Current.Exit();
    }

    public static async Task SalvarAsync(UIElement elemento, string arquivo)
    {
        var rtb = new RenderTargetBitmap();
        await rtb.RenderAsync(elemento);
        var pixels = await rtb.GetPixelsAsync();
        using var fluxo = new InMemoryRandomAccessStream();
        var codificador = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, fluxo);
        codificador.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied,
            (uint)rtb.PixelWidth, (uint)rtb.PixelHeight, 96, 96, pixels.ToArray());
        await codificador.FlushAsync();
        fluxo.Seek(0);
        var bytes = new byte[fluxo.Size];
        await fluxo.ReadAsync(bytes.AsBuffer(), (uint)fluxo.Size, InputStreamOptions.None);
        await File.WriteAllBytesAsync(arquivo, bytes);
    }
}
