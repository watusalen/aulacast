namespace AulaCast.Core;

/// Uma imagem BGRA de 8 bits por canal, linhas de `Stride` bytes (o formato do Windows.Graphics.Capture).
public sealed record ImagemBGRA(byte[] Pixels, int Largura, int Altura, int Stride)
{
    public static ImagemBGRA Vazia(int largura, int altura) => new(new byte[largura * altura * 4], largura, altura, largura * 4);
}

/// Contas de imagem da captura, sem depender do Windows (testáveis no Linux): tamanho de saída,
/// redução de escala e conversão para NV12, a entrada do codificador H.264.
public static class Imagem
{
    /// Tamanho da saída na proporção da fonte, sem faixas pretas e sem ampliar; lados pares
    /// (`ScreenCaptureService.tamanhoDeSaida` do Mac).
    public static (int Largura, int Altura) TamanhoDeSaida(double largura, double altura, double limiteLargura, double limiteAltura)
    {
        if (largura < 2 || altura < 2) return ((int)limiteLargura, (int)limiteAltura);
        var fator = Math.Min(1, Math.Min(limiteLargura / largura, limiteAltura / altura));
        static int Par(double v) => Math.Max(2, (int)Math.Floor(v) / 2 * 2);
        return (Par(largura * fator), Par(altura * fator));
    }

    /// Reduz (ou só copia) para `largura`×`altura` com filtro de área: cada pixel de saída é a média
    /// ponderada dos pixels de origem que ele cobre. Texto de slide fica legível, sem o serrilhado do
    /// vizinho mais próximo. Ampliar também funciona (vira bilinear de um vizinho).
    public static ImagemBGRA Redimensionar(ImagemBGRA origem, int largura, int altura)
    {
        if (largura == origem.Largura && altura == origem.Altura && origem.Stride == largura * 4) return origem;
        var colunas = Pesos(origem.Largura, largura);
        var linhas = Pesos(origem.Altura, altura);
        // Passo horizontal: origem.Altura linhas × largura colunas, 4 canais em inteiros (16.16).
        var meio = new int[origem.Altura * largura * 4];
        var src = origem.Pixels;
        Parallel.For(0, origem.Altura, y =>
        {
            var baseSrc = y * origem.Stride;
            var baseMeio = y * largura * 4;
            for (var x = 0; x < largura; x++)
            {
                var (inicio, pesos) = colunas[x];
                long b = 0, g = 0, r = 0, a = 0;
                for (var k = 0; k < pesos.Length; k++)
                {
                    var p = baseSrc + (inicio + k) * 4;
                    var w = pesos[k];
                    b += src[p] * w; g += src[p + 1] * w; r += src[p + 2] * w; a += src[p + 3] * w;
                }
                var o = baseMeio + x * 4;
                meio[o] = (int)(b >> 8); meio[o + 1] = (int)(g >> 8); meio[o + 2] = (int)(r >> 8); meio[o + 3] = (int)(a >> 8);
            }
        });
        var destino = ImagemBGRA.Vazia(largura, altura);
        var dst = destino.Pixels;
        Parallel.For(0, altura, y =>
        {
            var (inicio, pesos) = linhas[y];
            for (var x = 0; x < largura; x++)
            {
                long b = 0, g = 0, r = 0, a = 0;
                for (var k = 0; k < pesos.Length; k++)
                {
                    var p = ((inicio + k) * largura + x) * 4;
                    var w = pesos[k];
                    b += (long)meio[p] * w; g += (long)meio[p + 1] * w; r += (long)meio[p + 2] * w; a += (long)meio[p + 3] * w;
                }
                var o = (y * largura + x) * 4;
                dst[o] = Byte(b); dst[o + 1] = Byte(g); dst[o + 2] = Byte(r); dst[o + 3] = Byte(a);
            }
        });
        return destino;
    }

    // Soma dos pesos = 65536; o passo horizontal guarda 8 bits a mais de precisão (>> 8), o vertical
    // tira os 24 restantes com arredondamento.
    private static byte Byte(long v) => (byte)Math.Clamp((v + (1L << 23)) >> 24, 0, 255);

    /// Para cada pixel de saída, o primeiro pixel de origem que ele cobre e o peso de cada um.
    private static (int Inicio, int[] Pesos)[] Pesos(int origem, int destino)
    {
        var tabela = new (int, int[])[destino];
        var escala = (double)origem / destino;
        for (var i = 0; i < destino; i++)
        {
            double a, b;
            if (escala >= 1) { a = i * escala; b = a + escala; }
            else
            {
                // Ampliação: interpola entre os dois vizinhos do centro.
                var centro = (i + 0.5) * escala - 0.5;
                a = Math.Clamp(centro, 0, origem - 1);
                var i0 = (int)Math.Floor(a);
                var f = a - i0;
                var i1 = Math.Min(i0 + 1, origem - 1);
                tabela[i] = i1 == i0 ? (i0, new[] { 65536 }) : (i0, new[] { (int)Math.Round((1 - f) * 65536), 65536 - (int)Math.Round((1 - f) * 65536) });
                continue;
            }
            var inicio = (int)Math.Floor(a);
            var fim = Math.Min(origem, (int)Math.Ceiling(b - 1e-9));
            var pesos = new double[fim - inicio];
            for (var j = inicio; j < fim; j++) pesos[j - inicio] = Math.Min(b, j + 1) - Math.Max(a, j);
            var soma = pesos.Sum();
            var inteiros = pesos.Select(p => (int)Math.Round(p / soma * 65536)).ToArray();
            inteiros[^1] += 65536 - inteiros.Sum();
            tabela[i] = (inicio, inteiros);
        }
        return tabela;
    }

    /// BGRA para NV12 (Y cheio e UV intercalado em meia resolução), BT.709 em faixa limitada,
    /// como o codificador do Mac sinaliza. Largura e altura precisam ser pares.
    public static byte[] ParaNV12(ImagemBGRA img)
    {
        int w = img.Largura, h = img.Altura, s = img.Stride;
        var saida = new byte[w * h * 3 / 2];
        var p = img.Pixels;
        Parallel.For(0, h / 2, par =>
        {
            for (var dy = 0; dy < 2; dy++)
            {
                var y = par * 2 + dy;
                var linha = y * s;
                var linhaY = y * w;
                for (var x = 0; x < w; x++)
                {
                    var o = linha + x * 4;
                    saida[linhaY + x] = (byte)((47 * p[o + 2] + 157 * p[o + 1] + 16 * p[o] + 4096 + 128) >> 8);
                }
            }
            var l0 = par * 2 * s;
            var l1 = l0 + s;
            var uv = w * h + par * w;
            for (var x = 0; x < w; x += 2)
            {
                var o = x * 4;
                int b = p[l0 + o] + p[l0 + o + 4] + p[l1 + o] + p[l1 + o + 4];
                int g = p[l0 + o + 1] + p[l0 + o + 5] + p[l1 + o + 1] + p[l1 + o + 5];
                int r = p[l0 + o + 2] + p[l0 + o + 6] + p[l1 + o + 2] + p[l1 + o + 6];
                saida[uv + x] = (byte)Math.Clamp((-26 * r - 86 * g + 112 * b + (128 << 10) + 512) >> 10, 0, 255);
                saida[uv + x + 1] = (byte)Math.Clamp((112 * r - 102 * g - 10 * b + (128 << 10) + 512) >> 10, 0, 255);
            }
        });
        return saida;
    }

    /// Põe a imagem dentro de `largura`×`altura` sem distorcer: reduz para caber e centraliza, com
    /// faixas pretas onde sobrar. É o que o ScreenCaptureKit faz quando a janela transmitida muda de
    /// tamanho e a saída continua a mesma (o codificador não troca de tamanho no meio da sessão).
    public static ImagemBGRA Encaixar(ImagemBGRA origem, int largura, int altura)
    {
        if (origem.Largura == largura && origem.Altura == altura) return Redimensionar(origem, largura, altura);
        var fator = Math.Min((double)largura / Math.Max(1, origem.Largura), (double)altura / Math.Max(1, origem.Altura));
        int w = Math.Clamp((int)Math.Round(origem.Largura * fator), 1, largura), h = Math.Clamp((int)Math.Round(origem.Altura * fator), 1, altura);
        var reduzida = Redimensionar(origem, w, h);
        var saida = ImagemBGRA.Vazia(largura, altura);
        for (var i = 3; i < saida.Pixels.Length; i += 4) saida.Pixels[i] = 255;
        int x0 = (largura - w) / 2, y0 = (altura - h) / 2;
        for (var y = 0; y < h; y++)
            Buffer.BlockCopy(reduzida.Pixels, y * reduzida.Stride, saida.Pixels, (y0 + y) * saida.Stride + x0 * 4, w * 4);
        return saida;
    }

    /// Pinta de preto os retângulos (em pixels da imagem): é como o Windows esconde da transmissão a
    /// janela de um app oculto, já que a captura do monitor não exclui janelas de outros apps.
    public static void Tapar(ImagemBGRA img, IEnumerable<(int X, int Y, int Largura, int Altura)> retangulos)
    {
        foreach (var (rx, ry, rw, rh) in retangulos)
        {
            int x0 = Math.Max(0, rx), y0 = Math.Max(0, ry);
            int x1 = Math.Min(img.Largura, rx + rw), y1 = Math.Min(img.Altura, ry + rh);
            for (var y = y0; y < y1; y++)
            {
                var linha = y * img.Stride;
                for (var x = x0; x < x1; x++)
                {
                    var o = linha + x * 4;
                    img.Pixels[o] = 0; img.Pixels[o + 1] = 0; img.Pixels[o + 2] = 0; img.Pixels[o + 3] = 255;
                }
            }
        }
    }
}
