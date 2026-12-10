using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Shapes;

namespace AulaCast.App.Interface;

/// Página "Sobre o AulaCast" (`SobreView`): ícone, nome, versão, o que o app faz e os créditos.
public static class Sobre
{
    public const string Copyright = "Copyright © 2026 AulaCast. Todos os direitos reservados.";

    /// "Versão 1.0.0 (1)" no MSIX. O exe solto não tem pacote, como o `swift run` no Mac.
    public static string Versao
    {
        get
        {
            try
            {
                var v = Windows.ApplicationModel.Package.Current.Id.Version;
                return $"Versão {v.Major}.{v.Minor}.{v.Build} ({v.Revision})";
            }
            catch { return "Versão de desenvolvimento"; }
        }
    }

    public static FrameworkElement Conteudo()
    {
        var icone = new Image
        {
            Width = 104, Height = 104,
            Source = new BitmapImage(new Uri(System.IO.Path.Combine(AppContext.BaseDirectory, "Assets", "AulaCast-256.png"))),
        };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetAccessibilityView(icone, Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw);
        var versao = new Border
        {
            Background = M3.SurfaceContainer,
            CornerRadius = new CornerRadius(999),
            Padding = new Thickness(12, 4, 12, 4),
            HorizontalAlignment = HorizontalAlignment.Center,
            Child = Ui.Texto(Versao, Tipo.LabelMedium, M3.OnSurfaceVariant),
        };
        var nome = Ui.Texto("AulaCast", Tipo.DisplaySmall, M3.OnSurface);
        nome.HorizontalAlignment = HorizontalAlignment.Center;
        icone.HorizontalAlignment = HorizontalAlignment.Center;
        var cabecalho = Ui.Coluna(12, icone, nome, versao);
        cabecalho.Padding = new Thickness(0, 44, 0, 28);

        var titulo = Ui.Texto("Transmissão de tela em rede local", Tipo.TitleMedium, M3.OnSurface);
        titulo.HorizontalAlignment = HorizontalAlignment.Center;
        var descricao = Ui.Texto("O anfitrião transmite a própria tela e os participantes assistem pelo navegador, tudo dentro da mesma rede.", Tipo.BodyMedium, M3.OnSurfaceVariant);
        descricao.TextAlignment = TextAlignment.Center;
        descricao.TextWrapping = TextWrapping.Wrap;

        var creditos = Ui.Texto("Fontes: Google Sans Flex (SIL OFL 1.1) e Material Symbols Rounded (Apache 2.0)", Tipo.LabelSmall, M3.OnSurfaceVariant);
        var direitos = Ui.Texto(Copyright, Tipo.LabelSmall, M3.OnSurfaceVariant);
        foreach (var t in new[] { creditos, direitos }) { t.TextAlignment = TextAlignment.Center; t.TextWrapping = TextWrapping.Wrap; }

        var corpo = Ui.Coluna(20,
            Ui.Coluna(8, titulo, descricao),
            Ui.Coluna(10,
                Destaque("wifi_off", "Funciona sem internet", "Tudo na rede local"),
                Destaque("web_asset", "Nada para instalar", "Assista direto no navegador"),
                Destaque("group", "Chat e arquivos", "Mão levantada e compartilhamento")),
            new Rectangle { Height = 1, Fill = M3.OutlineVariant },
            Ui.Coluna(4, creditos, direitos));
        corpo.Padding = new Thickness(28, 8, 28, 28);

        return new Border
        {
            Width = 420,
            Background = M3.Surface,
            Child = Ui.Coluna(0, cabecalho, corpo),
        };
    }

    /// Uma linha de destaque: ícone num círculo tonal, título e detalhe.
    private static FrameworkElement Destaque(string icone, string titulo, string detalhe)
    {
        var circulo = new Grid { Width = 44, Height = 44 };
        circulo.Children.Add(new Ellipse { Fill = M3.SecondaryContainer });
        circulo.Children.Add(Ui.Icone(icone, 22, false, M3.OnSecondaryContainer).Centro());
        var textos = Ui.Coluna(2, Ui.Texto(titulo, Tipo.TitleSmall, M3.OnSurface), Ui.Texto(detalhe, Tipo.BodySmall, M3.OnSurfaceVariant));
        textos.VerticalAlignment = VerticalAlignment.Center;
        var linha = Ui.Linha(14, circulo, textos);
        var cartao = new Border
        {
            Background = M3.SurfaceContainer,
            CornerRadius = new CornerRadius(M3.Canto.Grande),
            Padding = new Thickness(14, 10, 14, 10),
            Child = linha,
        };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(cartao, $"{titulo}, {detalhe}");
        return cartao;
    }
}

/// A janela do "Sobre": criada uma vez e reaproveitada, aberta pelo menu da janela.
public static class SobreJanela
{
    private static Window? janela;
    /// Chamado com a janela aberta (o app a deixa fora da transmissão, como as outras).
    public static Action? AoAbrir { get; set; }

    public static void Mostrar()
    {
        if (janela != null) { janela.Activate(); return; }
        var conteudo = Sobre.Conteudo();
        var nova = new Window { Title = "Sobre o AulaCast", Content = conteudo, ExtendsContentIntoTitleBar = true };
        if (nova.AppWindow.Presenter is OverlappedPresenter p)
        {
            p.IsResizable = false;
            p.IsMaximizable = false;
            p.IsMinimizable = false;
        }
        var escala = Janelas.Escala(nova);
        nova.AppWindow.Resize(new Windows.Graphics.SizeInt32((int)(420 * escala), (int)(600 * escala)));
        conteudo.Loaded += (_, _) =>
        {
            conteudo.Measure(new Windows.Foundation.Size(420, double.PositiveInfinity));
            nova.AppWindow.Resize(new Windows.Graphics.SizeInt32((int)(420 * escala), (int)((conteudo.DesiredSize.Height + 8) * escala)));
        };
        Centralizar(nova);
        nova.Closed += (_, _) => janela = null;
        janela = nova;
        nova.Activate();
        AoAbrir?.Invoke();
    }

    private static void Centralizar(Window w)
    {
        var area = DisplayArea.GetFromWindowId(w.AppWindow.Id, DisplayAreaFallback.Primary).WorkArea;
        var t = w.AppWindow.Size;
        w.AppWindow.Move(new Windows.Graphics.PointInt32(area.X + (area.Width - t.Width) / 2, area.Y + (area.Height - t.Height) / 2));
    }
}
