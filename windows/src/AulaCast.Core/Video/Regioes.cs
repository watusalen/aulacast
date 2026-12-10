namespace AulaCast.Core;

public readonly record struct Retangulo(int X, int Y, int Largura, int Altura)
{
    public int Direita => X + Largura;
    public int Baixo => Y + Altura;
    public bool Vazio => Largura <= 0 || Altura <= 0;

    public Retangulo? Intersecao(Retangulo o)
    {
        int x0 = Math.Max(X, o.X), y0 = Math.Max(Y, o.Y), x1 = Math.Min(Direita, o.Direita), y1 = Math.Min(Baixo, o.Baixo);
        return x1 > x0 && y1 > y0 ? new Retangulo(x0, y0, x1 - x0, y1 - y0) : null;
    }
}

/// O que tapar na captura do monitor (Windows): a parte visível das janelas dos apps ocultos.
/// No Mac o ScreenCaptureKit tira a janela e mostra o que está atrás; o Windows.Graphics.Capture não
/// exclui janela de outro app, então a parte dela que aparece vira preto (ADR-015, PROGRESSO).
public static class Regioes
{
    /// `a` menos `b`, em até quatro retângulos.
    public static List<Retangulo> Subtrair(Retangulo a, Retangulo b)
    {
        if (a.Intersecao(b) is not { } i) return new() { a };
        var r = new List<Retangulo>();
        if (i.Y > a.Y) r.Add(new(a.X, a.Y, a.Largura, i.Y - a.Y));                       // em cima
        if (i.Baixo < a.Baixo) r.Add(new(a.X, i.Baixo, a.Largura, a.Baixo - i.Baixo));    // embaixo
        if (i.X > a.X) r.Add(new(a.X, i.Y, i.X - a.X, i.Altura));                         // à esquerda
        if (i.Direita < a.Direita) r.Add(new(i.Direita, i.Y, a.Direita - i.Direita, i.Altura)); // à direita
        return r;
    }

    /// Janelas da frente para trás; devolve o que se vê das ocultas (o que outra janela cobre fica).
    public static List<Retangulo> VisiveisDasOcultas(IEnumerable<(Retangulo Janela, bool Oculta)> daFrenteParaTras)
    {
        var acima = new List<Retangulo>();
        var resultado = new List<Retangulo>();
        foreach (var (janela, oculta) in daFrenteParaTras)
        {
            if (janela.Vazio) continue;
            if (oculta)
            {
                var pedacos = new List<Retangulo> { janela };
                foreach (var cobre in acima)
                    pedacos = pedacos.SelectMany(p => Subtrair(p, cobre)).Where(p => !p.Vazio).ToList();
                resultado.AddRange(pedacos);
            }
            acima.Add(janela);
        }
        return resultado;
    }

    /// Leva os retângulos da tela (pixels do monitor) para a imagem capturada.
    public static IEnumerable<(int X, int Y, int Largura, int Altura)> NaImagem(IEnumerable<Retangulo> naTela, Retangulo monitor, int largura, int altura)
    {
        if (monitor.Vazio) yield break;
        double ex = (double)largura / monitor.Largura, ey = (double)altura / monitor.Altura;
        foreach (var r in naTela)
        {
            if (r.Intersecao(monitor) is not { } i) continue;
            var x0 = (int)Math.Floor((i.X - monitor.X) * ex);
            var y0 = (int)Math.Floor((i.Y - monitor.Y) * ey);
            var x1 = (int)Math.Ceiling((i.Direita - monitor.X) * ex);
            var y1 = (int)Math.Ceiling((i.Baixo - monitor.Y) * ey);
            yield return (x0, y0, x1 - x0, y1 - y0);
        }
    }
}

/// Título e legenda do cartão de fonte (`SourceNaming`). Janela: "[App] Título".
public static class NomeDaFonte
{
    public static string Titulo(DisplaySource f)
    {
        if (f.Type != CaptureSourceType.Window) return "Tela inteira";
        var i = f.Name.IndexOf("] ", StringComparison.Ordinal);
        return i < 0 ? f.Name : f.Name[..i].Replace("[", "");
    }

    public static string Legenda(DisplaySource f)
    {
        if (f.Type != CaptureSourceType.Window) return f.Name;
        return string.Concat(f.Name.Split("] ").Skip(1));
    }

    /// Colunas da grade de fontes pela largura (uma a cada ~200 pt, de 2 a 6).
    public static int Colunas(double largura) => Math.Max(2, Math.Min(6, (int)((largura + 14) / 200)));
}
