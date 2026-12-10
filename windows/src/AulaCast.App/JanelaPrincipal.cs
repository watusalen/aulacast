using AulaCast.App.Interface;
using AulaCast.Core;
using AulaCast.Plataforma;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage.Pickers;
using Windows.System;

namespace AulaCast.App;

/// Janela do anfitrião (a `WindowGroup` do Mac): 1280×800, sem barra de título visível (o conteúdo vai
/// até o topo, como o `.hiddenTitleBar`), fundo `surfaceContainerLow`.
public sealed class JanelaPrincipal : Window
{
    private readonly Grid raiz = new();
    private Contexto? ctx;
    public PainelPrincipal? Painel { get; private set; }

    public JanelaPrincipal()
    {
        Title = "AulaCast";
        ExtendsContentIntoTitleBar = true;
        var escala = Janelas.Escala(this);
        AppWindow.Resize(new Windows.Graphics.SizeInt32((int)(1280 * escala), (int)(800 * escala)));
        AjustarMinimo(false);
        M3.Escuro = Application.Current.RequestedTheme == ApplicationTheme.Dark;
        raiz.Background = M3.SurfaceContainerLow;
        Content = raiz;
        Montar();
        // Tema do sistema trocado com o app aberto: as cores são lidas de novo e a tela é refeita.
        raiz.ActualThemeChanged += (_, _) =>
        {
            var escuro = raiz.ActualTheme == ElementTheme.Dark;
            if (escuro == M3.Escuro) return;
            M3.Escuro = escuro;
            Montar();
        };
    }

    public FrameworkElement Conteudo => raiz;

    /// Com o painel aberto a janela precisa de mais largura (1180), como no Mac.
    private void AjustarMinimo(bool painelAberto)
    {
        if (AppWindow.Presenter is not OverlappedPresenter p) return;
        var escala = Janelas.Escala(this);
        p.PreferredMinimumWidth = (int)((painelAberto ? 1180 : 900) * escala);
        p.PreferredMinimumHeight = (int)(620 * escala);
    }

    /// Liga a janela ao app: o painel principal, os atalhos e o menu da janela.
    public void Ligar(Contexto contexto)
    {
        ctx = contexto;
        Montar();
        // Os itens do menu do app do Mac ficam no menu da janela (Alt+Espaço).
        Janelas.InstalarNoMenuDaJanela(this,
            new Janelas.ItemDoMenu("Sobre o AulaCast", SobreJanela.Mostrar),
            null,
            new Janelas.ItemDoMenu("Mostrar pasta de dados no Explorador\tCtrl+Shift+D", MostrarPastaDeDados));
        // Ctrl+Alt+I abre e fecha o painel (⌥⌘I no Mac); Ctrl+Shift+D e Ctrl+W como no menu do Mac.
        Atalho(VirtualKey.I, VirtualKeyModifiers.Control | VirtualKeyModifiers.Menu, () => Painel?.AlternarPainel());
        Atalho(VirtualKey.D, VirtualKeyModifiers.Control | VirtualKeyModifiers.Shift, MostrarPastaDeDados);
        Atalho(VirtualKey.W, VirtualKeyModifiers.Control, Close);
    }

    public static void MostrarPastaDeDados()
    {
        try { Directory.CreateDirectory(PastasDoApp.Raiz); } catch { }
        Sistema.MostrarNoExplorador(PastasDoApp.Raiz);
    }

    private void Atalho(VirtualKey tecla, VirtualKeyModifiers mods, Action acao)
    {
        var a = new KeyboardAccelerator { Key = tecla, Modifiers = mods };
        a.Invoked += (_, e) => { e.Handled = true; acao(); };
        raiz.KeyboardAccelerators.Add(a);
    }

    /// Modo das capturas do CI: a tela no tamanho padrão do Mac (1280×800), mesmo que o monitor do CI
    /// seja menor (o Canvas não corta).
    public void MostrarParaCaptura(Contexto contexto, Func<Aba, IPainelLateral?>? painelDaCena = null)
    {
        ctx = contexto;
        Montar();
        if (Painel == null) return;
        if (painelDaCena != null) Painel.CriarPainel = aba => painelDaCena(aba) ?? CriarPainel(aba, contexto);
        Painel.Width = 1280;
        Painel.Height = 800;
        raiz.Children.Clear();
        var tela = new Canvas();
        tela.Children.Add(Painel);
        raiz.Children.Add(tela);
    }

    public void Montar()
    {
        raiz.Children.Clear();
        raiz.Background = M3.SurfaceContainerLow;
        if (ctx == null) { raiz.Children.Add(Amostra.Componentes()); return; }
        Painel?.Desligar();
        var contexto = ctx;
        Painel = new PainelPrincipal(contexto) { CriarPainel = aba => CriarPainel(aba, contexto) };
        Painel.PainelMudou += AjustarMinimo;
        AjustarMinimo(contexto.Preferencias.PainelAberto);
        raiz.Children.Add(Painel);
    }

    public static IPainelLateral CriarPainel(Aba aba, Contexto ctx) => aba switch
    {
        Aba.Apresentar => new PainelApresentar(ctx),
        Aba.Chat => new PainelChat(ctx),
        Aba.Ferramentas => new PainelFerramentas(ctx),
        Aba.Alunos => new PainelParticipantes(ctx),
        Aba.Arquivos => new PainelArquivos(ctx),
        Aba.Configuracoes => new PainelConfiguracoes(ctx),
        Aba.Jogo => new PainelJogo(ctx),
        Aba.Enquete => new PainelEnquetes(ctx) { VoltarAFerramentas = () => ctx.IrPara(Aba.Ferramentas), Fechar = () => ctx.FecharPainel() },
        _ => new PainelEmBreve(aba),
    };
}

/// O contexto de verdade: miniaturas e janelas do Windows, Explorador, seletores e área de transferência.
public static class Contextos
{
    public static Contexto Real(Servicos s, Window janela) => new()
    {
        Vm = s.Vm,
        Captura = s.Captura,
        Fila = janela.DispatcherQueue,
        Miniatura = Miniaturas.De,
        AppsAbertos = FontesDeCaptura.AppsAbertos,
        AbrirNoExplorador = Sistema.MostrarNoExplorador,
        AbrirArquivo = Sistema.Abrir,
        Copiar = texto =>
        {
            var pacote = new DataPackage();
            pacote.SetText(texto);
            Clipboard.SetContent(pacote);
        },
        EscolherArquivos = async () =>
        {
            var seletor = new FileOpenPicker();
            WinRT.Interop.InitializeWithWindow.Initialize(seletor, Janelas.Hwnd(janela));
            seletor.FileTypeFilter.Add("*");
            var arquivos = await seletor.PickMultipleFilesAsync();
            return arquivos?.Select(a => a.Path).ToList() ?? new List<string>();
        },
        EscolherPasta = async () =>
        {
            var seletor = new FolderPicker();
            WinRT.Interop.InitializeWithWindow.Initialize(seletor, Janelas.Hwnd(janela));
            seletor.FileTypeFilter.Add("*");
            return (await seletor.PickSingleFolderAsync())?.Path;
        },
        SalvarComo = async nome =>
        {
            var seletor = new FileSavePicker { SuggestedFileName = Path.GetFileNameWithoutExtension(nome) };
            WinRT.Interop.InitializeWithWindow.Initialize(seletor, Janelas.Hwnd(janela));
            var ext = Path.GetExtension(nome);
            seletor.FileTypeChoices.Add(string.IsNullOrEmpty(ext) ? "Arquivo" : ext.TrimStart('.').ToUpperInvariant(), new List<string> { string.IsNullOrEmpty(ext) ? "." : ext });
            return (await seletor.PickSaveFileAsync())?.Path;
        },
        Preferencias = Preferencias.Carregar(),
    };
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
