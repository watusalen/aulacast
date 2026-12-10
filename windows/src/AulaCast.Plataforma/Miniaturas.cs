using AulaCast.Core;

namespace AulaCast.Plataforma;

/// Miniatura de cada fonte para o painel "Apresentar" (`captureThumbnails` do Mac), pelo GDI:
/// `PrintWindow` para janela (funciona mesmo coberta) e `BitBlt` da tela para monitor.
public static class Miniaturas
{
    public const int LarguraMaxima = 400;

    public static ImagemBGRA? De(DisplaySource fonte)
    {
        try
        {
            ImagemBGRA? img;
            if (fonte.Type == CaptureSourceType.Window)
            {
                var hwnd = new IntPtr(fonte.Handle);
                if (!Nativo.IsWindow(hwnd) || Nativo.IsIconic(hwnd)) return null;
                Nativo.GetWindowRect(hwnd, out var r);
                img = Copiar(r.Largura, r.Altura, (dc, _) => Nativo.PrintWindow(hwnd, dc, Nativo.PW_RENDERFULLCONTENT));
            }
            else
            {
                var m = FontesDeCaptura.Monitores().FirstOrDefault(x => x.Hmonitor.ToInt64() == fonte.Handle).Retangulo;
                if (m.Vazio) return null;
                img = Copiar(m.Largura, m.Altura, (dc, tela) =>
                    Nativo.BitBlt(dc, 0, 0, m.Largura, m.Altura, tela, m.X, m.Y, Nativo.SRCCOPY | Nativo.CAPTUREBLT));
            }
            if (img == null) return null;
            var (w, h) = Imagem.TamanhoDeSaida(img.Largura, img.Altura, LarguraMaxima, LarguraMaxima);
            return Imagem.Redimensionar(img, w, h);
        }
        catch { return null; }
    }

    private static ImagemBGRA? Copiar(int largura, int altura, Func<IntPtr, IntPtr, bool> desenhar)
    {
        if (largura < 2 || altura < 2) return null;
        var tela = Nativo.GetDC(IntPtr.Zero);
        var dc = Nativo.CreateCompatibleDC(tela);
        var bmp = Nativo.CreateCompatibleBitmap(tela, largura, altura);
        var antigo = Nativo.SelectObject(dc, bmp);
        try
        {
            if (!desenhar(dc, tela)) return null;
            var info = new Nativo.BITMAPINFOHEADER
            {
                biSize = System.Runtime.InteropServices.Marshal.SizeOf<Nativo.BITMAPINFOHEADER>(),
                biWidth = largura, biHeight = -altura, biPlanes = 1, biBitCount = 32,
            };
            var pixels = new byte[largura * altura * 4];
            Nativo.SelectObject(dc, antigo);
            if (Nativo.GetDIBits(dc, bmp, 0, (uint)altura, pixels, ref info, 0) == 0) return null;
            for (var i = 3; i < pixels.Length; i += 4) pixels[i] = 255;
            return new ImagemBGRA(pixels, largura, altura, largura * 4);
        }
        finally
        {
            Nativo.SelectObject(dc, antigo);
            Nativo.DeleteObject(bmp);
            Nativo.DeleteDC(dc);
            Nativo.ReleaseDC(IntPtr.Zero, tela);
        }
    }
}
