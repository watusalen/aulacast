using System.Runtime.InteropServices.WindowsRuntime;
using AulaCast.Core;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Storage.Streams;

namespace AulaCast.App.Interface;

/// O que as telas precisam além do view model: a captura (fontes, qualidade, apps ocultos), as
/// miniaturas e as ações que dependem do sistema (abrir pasta, escolher arquivo, área de transferência).
/// O app liga o de verdade; o modo de capturas do CI liga dados de exemplo.
public sealed class Contexto
{
    public required MainViewModel Vm { get; init; }
    public required ICapturaDeTela Captura { get; init; }
    public required DispatcherQueue Fila { get; init; }
    /// Miniatura de uma fonte (fora da thread da tela).
    public Func<DisplaySource, ImagemBGRA?> Miniatura { get; init; } = _ => null;
    /// Apps com janela aberta, para ocultar da transmissão.
    public Func<IReadOnlyList<HiddenApp>> AppsAbertos { get; init; } = () => Array.Empty<HiddenApp>();
    public Action<string> AbrirNoExplorador { get; init; } = _ => { };
    public Action<string> AbrirArquivo { get; init; } = _ => { };
    public Func<Task<IReadOnlyList<string>>> EscolherArquivos { get; init; } = () => Task.FromResult<IReadOnlyList<string>>(Array.Empty<string>());
    public Func<Task<string?>> EscolherPasta { get; init; } = () => Task.FromResult<string?>(null);
    /// "Salvar como": o caminho escolhido para um arquivo com o nome sugerido.
    public Func<string, Task<string?>> SalvarComo { get; init; } = _ => Task.FromResult<string?>(null);
    public Action<string> Copiar { get; init; } = _ => { };
    public Preferencias Preferencias { get; init; } = new();
    /// Abre uma área do painel lateral (o painel principal liga ao montar).
    public Action<Aba> IrPara { get; set; } = _ => { };
    public Action FecharPainel { get; set; } = () => { };
    /// Hora atual (o CI fixa uma, para a captura sair igual).
    public Func<DateTime> Agora { get; init; } = () => DateTime.Now;
    /// Modo das capturas do CI: sem laços de atualização nem animações.
    public bool Estatico { get; init; }

    public void NaTela(Action a)
    {
        if (Fila.HasThreadAccess) a();
        else Fila.TryEnqueue(() => a());
    }
}

/// Conversões de imagem para o XAML.
public static class Imagens
{
    public static WriteableBitmap? DeBGRA(ImagemBGRA? img)
    {
        if (img == null || img.Largura < 1 || img.Altura < 1) return null;
        var compacta = img.Stride == img.Largura * 4 ? img : Imagem.Redimensionar(img, img.Largura, img.Altura);
        var bmp = new WriteableBitmap(compacta.Largura, compacta.Altura);
        using (var fluxo = bmp.PixelBuffer.AsStream()) fluxo.Write(compacta.Pixels, 0, compacta.Pixels.Length);
        bmp.Invalidate();
        return bmp;
    }

    public static async Task<ImageSource?> DeJpeg(byte[]? jpeg)
    {
        if (jpeg is not { Length: > 0 }) return null;
        try
        {
            using var fluxo = new InMemoryRandomAccessStream();
            await fluxo.WriteAsync(jpeg.AsBuffer());
            fluxo.Seek(0);
            var bmp = new BitmapImage();
            await bmp.SetSourceAsync(fluxo);
            return bmp;
        }
        catch { return null; }
    }
}
