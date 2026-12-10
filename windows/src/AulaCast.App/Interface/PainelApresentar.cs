using AulaCast.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace AulaCast.App.Interface;

/// Painel "Escolher tela" (`SourcePickerView`): o anfitrião escolhe o monitor ou a janela que os
/// participantes veem. Cartões com miniatura; botão direito numa janela oculta o app da transmissão.
public sealed class PainelApresentar : IPainelLateral
{
    private readonly Contexto ctx;
    private readonly Grid raiz = new();
    private readonly Dictionary<string, ImageSource?> miniaturas = new();
    private readonly CancellationTokenSource parar = new();
    private int colunas = 2;

    public FrameworkElement Raiz => raiz;

    public PainelApresentar(Contexto ctx)
    {
        this.ctx = ctx;
        raiz.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        raiz.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        raiz.RowSpacing = 8;
        raiz.SizeChanged += (_, e) =>
        {
            var novas = NomeDaFonte.Colunas(e.NewSize.Width - 32);
            if (novas != colunas) { colunas = novas; Atualizar(); }
        };
        raiz.Unloaded += (_, _) => parar.Cancel();
        if (!ctx.Estatico) _ = ManterListaAtualizada(parar.Token);
        Atualizar();
    }

    /// Preenche as miniaturas já prontas (modo de capturas do CI).
    public void DefinirMiniaturas(IReadOnlyDictionary<string, ImageSource?> prontas)
    {
        foreach (var (id, img) in prontas) miniaturas[id] = img;
        Atualizar();
    }

    /// Revarre as fontes de tempos em tempos (5 s; 15 s transmitindo, para não disputar CPU com o envio).
    private async Task ManterListaAtualizada(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            await ctx.Captura.FetchAvailableSources();
            await CapturarMiniaturas();
            try { await Task.Delay(ctx.Captura.IsRecording ? 15000 : 5000, ct); } catch { return; }
        }
    }

    private async Task CapturarMiniaturas()
    {
        var fontes = ctx.Captura.AvailableSources.ToList();
        var geradas = await Task.Run(() => fontes.Select(f => (f.Id, Img: ctx.Miniatura(f))).ToList());
        ctx.NaTela(() =>
        {
            miniaturas.Clear();
            foreach (var (id, img) in geradas) miniaturas[id] = Imagens.DeBGRA(img);
            Atualizar();
        });
    }

    public void Atualizar()
    {
        raiz.Children.Clear();
        var topo = Layout.Grade("*,auto");
        topo.Padding = new Thickness(24, 0, 12, 0);
        topo.Children.Add(Ui.Texto("O que os participantes vão ver", Tipo.BodyMedium, M3.OnSurfaceVariant).UmaLinha().Centro().Esquerda());
        topo.Children.Add(new BotaoDeIcone("refresh", () => _ = Recarregar(), VarianteDoIcone.Padrao, 36, ajuda: "Atualizar a lista").Coluna(1));
        raiz.Children.Add(topo);

        var fontes = ctx.Captura.AvailableSources;
        if (fontes.Count == 0)
        {
            var vazio = Ui.Coluna(10,
                Ui.Icone("desktop_windows", 40, false, M3.OnSurfaceVariant).Centro(),
                Ui.Texto("Nenhuma tela encontrada", Tipo.TitleMedium, M3.OnSurface).Centro());
            raiz.Children.Add(vazio.Centro().NaLinha(1));
            return;
        }
        var grade = new Grid { ColumnSpacing = 12, RowSpacing = 12, Padding = new Thickness(16, 0, 16, 16) };
        for (var c = 0; c < colunas; c++) grade.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var ocultos = ctx.Captura.AppsOcultos.Select(a => a.BundleID).ToHashSet(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < fontes.Count; i++)
        {
            if (i % colunas == 0) grade.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var f = fontes[i];
            var oculta = f.OwnerAppId is { } app && ocultos.Contains(app);
            var cartao = Cartao(f, miniaturas.GetValueOrDefault(f.Id), ctx.Captura.SelectedSource?.Id == f.Id, oculta);
            Grid.SetRow(cartao, i / colunas);
            Grid.SetColumn(cartao, i % colunas);
            grade.Children.Add(cartao);
        }
        raiz.Children.Add(new ScrollViewer { Content = grade, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }.NaLinha(1));
    }

    private async Task Recarregar()
    {
        await ctx.Captura.FetchAvailableSources();
        await CapturarMiniaturas();
    }

    /// Cartão de fonte (`SourceCard`): miniatura 16:10 de cantos grandes, título e legenda; a escolhida
    /// tem contorno na cor primária e o selo de "check"; o app oculto fica esmaecido com o olho riscado.
    private FrameworkElement Cartao(DisplaySource fonte, ImageSource? miniatura, bool escolhida, bool oculta)
    {
        var quadro = new Grid { Background = M3.SurfaceContainerHighest, CornerRadius = new CornerRadius(M3.Canto.Grande) };
        quadro.SizeChanged += (_, e) => { if (Math.Abs(quadro.Height - e.NewSize.Width * 10 / 16) > 0.5) quadro.Height = e.NewSize.Width * 10 / 16; };
        if (miniatura != null)
            quadro.Children.Add(new Image { Source = miniatura, Stretch = Stretch.UniformToFill, Opacity = oculta ? 0.4 : 1 });
        else
            quadro.Children.Add(Ui.Icone(fonte.Type == CaptureSourceType.Display ? "desktop_windows" : "web_asset", 28, false, M3.OnSurfaceVariant).Centro());
        quadro.Children.Add(new Border
        {
            CornerRadius = new CornerRadius(M3.Canto.Grande),
            BorderBrush = escolhida ? M3.Primary : M3.OutlineVariant,
            BorderThickness = new Thickness(escolhida ? 3 : 1),
            IsHitTestVisible = false,
        });
        if (escolhida)
        {
            var selo = new Grid { Width = 24, Height = 24, Margin = new Thickness(8), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top };
            selo.Children.Add(new Microsoft.UI.Xaml.Shapes.Ellipse { Fill = M3.Surface, Margin = new Thickness(3) });
            selo.Children.Add(Ui.Icone("check_circle", 24, true, M3.Primary));
            quadro.Children.Add(selo);
        }
        if (oculta)
            quadro.Children.Add(new Border
            {
                Background = M3.Surface, CornerRadius = new CornerRadius(30), Padding = new Thickness(14),
                Child = Ui.Icone("visibility_off", 32, false, M3.OnSurface),
            }.Centro());

        var textos = Ui.Coluna(0,
            Ui.Texto(NomeDaFonte.Titulo(fonte), Tipo.LabelLarge, escolhida ? M3.Primary : M3.OnSurface).UmaLinha(),
            Ui.Texto(NomeDaFonte.Legenda(fonte), Tipo.BodySmall, M3.OnSurfaceVariant).UmaLinha());
        textos.Padding = new Thickness(4, 0, 4, 0);
        var corpo = Ui.Coluna(8, quadro, textos);
        var clicavel = new Clicavel(corpo, M3.Transparente, new CornerRadius(M3.Canto.Grande))
        {
            AoClicar = () => { ctx.Captura.SelectedSource = fonte; Atualizar(); },
        };
        var podeOcultar = fonte.Type == CaptureSourceType.Window && fonte.OwnerAppId != null;
        ToolTipService.SetToolTip(clicavel, podeOcultar ? $"{fonte.Name} — botão direito oculta da transmissão" : fonte.Name);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(clicavel, fonte.Name);
        if (podeOcultar)
        {
            var item = new MenuFlyoutItem
            {
                Text = oculta ? "Mostrar na transmissão" : "Ocultar da transmissão",
                Icon = new FontIcon { Glyph = char.ConvertFromUtf32(oculta ? 0xE8F4 : 0xE8F5), FontFamily = M3.FonteDeIcones(false) },
            };
            item.Click += (_, _) =>
            {
                if (oculta) ctx.Captura.MostrarApp(fonte.OwnerAppId!);
                else ctx.Captura.OcultarApp(fonte.OwnerAppId!, NomeDaFonte.Titulo(fonte));
                Atualizar();
            };
            clicavel.ContextFlyout = new MenuFlyout { Items = { item } };
        }
        return clicavel;
    }
}
