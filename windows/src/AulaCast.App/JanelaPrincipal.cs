using AulaCast.App.Interface;
using AulaCast.Core;
using AulaCast.Plataforma;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace AulaCast.App;

/// Janela do anfitrião (a `WindowGroup` do Mac): 1280×800, sem barra de título visível (o conteúdo vai
/// até o topo, como o `.hiddenTitleBar`), fundo `surfaceContainerLow`.
public sealed class JanelaPrincipal : Window
{
    private readonly MainViewModel? vm;
    private readonly Grid raiz = new();

    public JanelaPrincipal(MainViewModel? vm, CapturaDeTelaService? captura)
    {
        this.vm = vm;
        Title = "AulaCast";
        ExtendsContentIntoTitleBar = true;
        AppWindow.Resize(new Windows.Graphics.SizeInt32(1280, 800));
        if (AppWindow.Presenter is OverlappedPresenter p)
        {
            p.PreferredMinimumWidth = 900;
            p.PreferredMinimumHeight = 620;
        }
        M3.Escuro = Application.Current.RequestedTheme == ApplicationTheme.Dark;
        raiz.Background = M3.SurfaceContainerLow;
        Content = raiz;
        Montar();
    }

    public FrameworkElement Conteudo => raiz;

    public void Montar()
    {
        raiz.Children.Clear();
        raiz.Background = M3.SurfaceContainerLow;
        raiz.Children.Add(Amostra.Componentes());
    }
}

/// Amostra dos componentes M3, para conferir fontes, ícones e cores no CI.
public static class Amostra
{
    public static FrameworkElement Componentes()
    {
        var icones = Ui.Linha(12);
        foreach (var n in new[] { "present_to_all", "chat", "back_hand", "push_pin", "apps", "bar_chart", "gamepad", "carta", "upload", "chevron_left", "remove" })
            icones.Children.Add(Ui.Icone(n, 24, false, M3.OnSurface));
        var cheios = Ui.Linha(12);
        foreach (var n in new[] { "present_to_all", "chat", "back_hand", "push_pin", "error", "pause_circle" })
            cheios.Children.Add(Ui.Icone(n, 24, true, M3.Primary));
        var botoes = Ui.Linha(12,
            new BotaoDeIcone("present_to_all", () => { }, selecionado: true, ajuda: "Escolher tela ou janela"),
            new BotaoDeIcone("pause", () => { }, ajuda: "Pausar"),
            new BotaoDeIcone("chat", () => { }, VarianteDoIcone.Padrao, contador: 3, ajuda: "Chat"),
            new BotaoDeIcone("apps", () => { }, VarianteDoIcone.Padrao, contador: 2, contadorDeAtencao: true, ajuda: "Ferramentas"),
            new Botao("Iniciar transmissão", () => { }, "play_arrow", altura: 48),
            new Botao("Encerrar transmissão", () => { }, "stop", VarianteDoBotao.Perigo, 48, 140),
            new Botao("Escolher tela", () => { }, "present_to_all", VarianteDoBotao.Tonal));
        // Diagnóstico das fontes no exe solto: ms-appx, caminho absoluto e URI de arquivo.
        var pasta = Path.Combine(AppContext.BaseDirectory, "Assets", "Fonts");
        var formas = Ui.Coluna(4);
        foreach (var (rotulo, fonte) in new[]
        {
            ("ms-appx", "ms-appx:///Assets/Fonts/AulaCastIcones.ttf#AulaCast Icones"),
            ("caminho", Path.Combine(pasta, "AulaCastIcones.ttf") + "#AulaCast Icones"),
            ("file", new Uri(Path.Combine(pasta, "AulaCastIcones.ttf")).AbsoluteUri + "#AulaCast Icones"),
        })
            formas.Children.Add(Ui.Linha(8, Ui.Texto(rotulo, Tipo.BodyMedium),
                new TextBlock { Text = char.ConvertFromUtf32(0xE0DF) + char.ConvertFromUtf32(0xE0C9), FontSize = 24, FontFamily = new Microsoft.UI.Xaml.Media.FontFamily(fonte) }));
        var tipos = Ui.Coluna(4);
        foreach (var t in Enum.GetValues<Tipo>()) tipos.Children.Add(Ui.Texto($"{t}: O que os participantes vão ver", t));
        var conteudo = Ui.Coluna(20,
            Ui.Texto("AulaCast", Tipo.DisplaySmall),
            formas, icones, cheios, botoes,
            new LinhaDeAlternancia("Mostrar o AulaCast na transmissão", false, _ => { }, "O painel fica de fora por padrão"),
            new LinhaDeAlternancia("Chat liberado", true, _ => { }, icone: "chat"),
            tipos);
        conteudo.Margin = new Thickness(32, 48, 32, 32);
        return new ScrollViewer { Content = conteudo };
    }
}
