using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;
using Windows.System;
using Path = Microsoft.UI.Xaml.Shapes.Path;

namespace AulaCast.App.Interface;

/// Os componentes do `M3.swift` do Mac, montados em código. Nada de estilo Fluent: cada um desenha a
/// própria forma, a camada de estado (8% no hover, 10% no clique) e o encolhimento do clique.
public static class Ui
{
    // MARK: Texto

    public static TextBlock Texto(string texto, Tipo tipo, Brush? cor = null, int? peso = null, double? tamanho = null)
    {
        var t = new TextBlock
        {
            Text = texto,
            FontFamily = M3.FonteDeTexto(peso ?? tipo.Peso()),
            FontSize = tamanho ?? tipo.Tamanho(),
            Foreground = cor ?? M3.OnSurface,
            TextWrapping = TextWrapping.WrapWholeWords,
            TextTrimming = TextTrimming.CharacterEllipsis,
            IsTextScaleFactorEnabled = false,
        };
        return t;
    }

    public static TextBlock UmaLinha(this TextBlock t)
    {
        t.TextWrapping = TextWrapping.NoWrap;
        t.MaxLines = 1;
        return t;
    }

    public static T Margem<T>(this T e, double esquerda, double cima, double direita, double baixo) where T : FrameworkElement
    {
        e.Margin = new Thickness(esquerda, cima, direita, baixo);
        return e;
    }

    public static T Margem<T>(this T e, double todas) where T : FrameworkElement { e.Margin = new Thickness(todas); return e; }

    public static T Ajuda<T>(this T e, string texto) where T : FrameworkElement
    {
        if (string.IsNullOrEmpty(texto)) return e;
        ToolTipService.SetToolTip(e, texto);
        AutomationProperties.SetName(e, texto);
        return e;
    }

    // MARK: Ícone

    public static FrameworkElement Icone(string nome, double tamanho = 24, bool preenchido = false, Brush? cor = null)
    {
        cor ??= M3.OnSurface;
        if (Icones.Desenhados.Contains(nome)) return Desenho(nome, tamanho, cor);
        var codigo = Icones.Codigos.TryGetValue(nome, out var c) ? c : 0xE88E;
        return new TextBlock
        {
            Text = char.ConvertFromUtf32(codigo),
            FontFamily = M3.FonteDeIcones(preenchido),
            FontSize = tamanho,
            Foreground = cor,
            Width = tamanho,
            Height = tamanho,
            LineHeight = tamanho,
            LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
            TextAlignment = TextAlignment.Center,
            IsTextScaleFactorEnabled = false,
            IsHitTestVisible = false,
        };
    }

    /// Ícones que o Mac desenha como forma, na mesma grade de 24.
    private static FrameworkElement Desenho(string nome, double tamanho, Brush cor)
    {
        var tela = new Canvas { Width = 24, Height = 24 };
        void Preencher(Geometry g) => tela.Children.Add(new Path { Data = g, Fill = cor });
        void Tracar(Geometry g, double espessura) => tela.Children.Add(new Path
        {
            Data = g, Stroke = cor, StrokeThickness = espessura,
            StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round,
        });
        switch (nome)
        {
            case "bar_chart":
                foreach (var (x, topo) in new[] { (4.0, 12.0), (10.0, 4.0), (16.0, 9.0) })
                    Preencher(new RectangleGeometry { Rect = new Rect(x, topo, 4, 20 - topo) });
                break;
            case "apps":
                for (var l = 0; l < 3; l++)
                    for (var col = 0; col < 3; col++)
                        Preencher(new EllipseGeometry { Center = new Point(5 + col * 7, 5 + l * 7), RadiusX = 2, RadiusY = 2 });
                break;
            case "chevron_left":
                Tracar(Linhas((14.5, 6.5), (9, 12), (14.5, 17.5)), 2);
                break;
            case "remove":
                Tracar(Linhas((6, 12), (18, 12)), 2);
                break;
            case "upload":
                Tracar(Linhas((12, 16), (12, 4)), 2);
                Tracar(Linhas((7, 9), (12, 4), (17, 9)), 2);
                Tracar(Figura((5, 15), f =>
                {
                    f.Segments.Add(new LineSegment { Point = new Point(5, 18) });
                    f.Segments.Add(new QuadraticBezierSegment { Point1 = new Point(5, 20), Point2 = new Point(7, 20) });
                    f.Segments.Add(new LineSegment { Point = new Point(17, 20) });
                    f.Segments.Add(new QuadraticBezierSegment { Point1 = new Point(19, 20), Point2 = new Point(19, 18) });
                    f.Segments.Add(new LineSegment { Point = new Point(19, 15) });
                }), 2);
                break;
            case "carta":
                Tracar(new RectangleGeometry { Rect = new Rect(4.5, 2.5, 15, 19) }, 1.7);
                Preencher(Naipe());
                break;
            case "gamepad":
                Tracar(Controle(), 1.6);
                Preencher(new RectangleGeometry { Rect = new Rect(6.7, 8.7, 1.6, 4.6) });
                Preencher(new RectangleGeometry { Rect = new Rect(5.2, 10.2, 4.6, 1.6) });
                Preencher(new EllipseGeometry { Center = new Point(16, 10.2), RadiusX = 1.1, RadiusY = 1.1 });
                Preencher(new EllipseGeometry { Center = new Point(18, 12.2), RadiusX = 1.1, RadiusY = 1.1 });
                break;
        }
        tela.RenderTransform = new ScaleTransform { ScaleX = tamanho / 24, ScaleY = tamanho / 24 };
        return new Grid { Width = tamanho, Height = tamanho, Children = { tela }, IsHitTestVisible = false };
    }

    private static PathGeometry Linhas(params (double X, double Y)[] pontos)
    {
        var f = new PathFigure { StartPoint = new Point(pontos[0].X, pontos[0].Y), IsClosed = false };
        foreach (var p in pontos.Skip(1)) f.Segments.Add(new LineSegment { Point = new Point(p.X, p.Y) });
        return new PathGeometry { Figures = { f } };
    }

    private static PathGeometry Figura((double X, double Y) inicio, Action<PathFigure> montar, bool fechada = false)
    {
        var f = new PathFigure { StartPoint = new Point(inicio.X, inicio.Y), IsClosed = fechada, IsFilled = fechada };
        montar(f);
        return new PathGeometry { Figures = { f } };
    }

    private static BezierSegment Curva(double x, double y, double c1x, double c1y, double c2x, double c2y) =>
        new() { Point1 = new Point(c1x, c1y), Point2 = new Point(c2x, c2y), Point3 = new Point(x, y) };

    /// Espadas da carta do 21 (`CartaDeEspadas`): topo em (12; 8,2), 8,5 de altura e 7,6 de largura.
    private static PathGeometry Naipe()
    {
        double cx = 12, t = 8.2, h = 8.5, w = 7.6;
        return Figura((cx, t), f =>
        {
            f.Segments.Add(Curva(cx - w / 2, t + h * 0.62, cx - w * 0.12, t + h * 0.18, cx - w / 2, t + h * 0.36));
            f.Segments.Add(Curva(cx - w * 0.04, t + h * 0.74, cx - w / 2, t + h * 0.95, cx - w * 0.2, t + h * 0.9));
            f.Segments.Add(new LineSegment { Point = new Point(cx - w * 0.22, t + h) });
            f.Segments.Add(new LineSegment { Point = new Point(cx + w * 0.22, t + h) });
            f.Segments.Add(new LineSegment { Point = new Point(cx + w * 0.04, t + h * 0.74) });
            f.Segments.Add(Curva(cx + w / 2, t + h * 0.62, cx + w * 0.2, t + h * 0.9, cx + w / 2, t + h * 0.95));
            f.Segments.Add(Curva(cx, t, cx + w / 2, t + h * 0.36, cx + w * 0.12, t + h * 0.18));
        }, fechada: true);
    }

    /// Controle de videogame em contorno (`ControleDeJogo`).
    private static PathGeometry Controle() => Figura((7.5, 7), f =>
    {
        f.Segments.Add(new LineSegment { Point = new Point(16.5, 7) });
        f.Segments.Add(Curva(21.6, 12, 19, 7, 21, 9));
        f.Segments.Add(Curva(20, 17.5, 22, 14.5, 22, 16.5));
        f.Segments.Add(Curva(16.8, 15.8, 18.5, 18.2, 17.5, 16.8));
        f.Segments.Add(Curva(15.4, 15, 16.4, 15.2, 16, 15));
        f.Segments.Add(new LineSegment { Point = new Point(8.6, 15) });
        f.Segments.Add(Curva(7.2, 15.8, 8, 15, 7.6, 15.2));
        f.Segments.Add(Curva(4, 17.5, 6.5, 16.8, 5.5, 18.2));
        f.Segments.Add(Curva(2.4, 12, 2, 16.5, 2, 14.5));
        f.Segments.Add(Curva(7.5, 7, 3, 9, 5, 7));
    }, fechada: true);

    // MARK: Divisor, contador, superfície

    /// Linha de 1 em `outlineVariant`. `recuo` 0 = largura total.
    public static FrameworkElement Divisor(double recuo = 0) =>
        new Rectangle { Height = 1, Fill = M3.OutlineVariant, Margin = new Thickness(recuo, 0, recuo, 0), IsHitTestVisible = false };

    /// Selo de contagem: neutro para quantidades, vermelho para não lido, âmbar para mãos levantadas.
    public static FrameworkElement Contador(int valor, bool neutro = false, bool atencao = false)
    {
        var fundo = atencao ? M3.AtencaoForte : neutro ? M3.SecondaryContainer : M3.Danger;
        var frente = atencao ? M3.OnAtencaoForte : neutro ? M3.OnSecondaryContainer : M3.Pincel(0xFFFFFF);
        return new Border
        {
            Background = fundo,
            BorderBrush = M3.Surface,
            BorderThickness = new Thickness(2),
            CornerRadius = new CornerRadius(11),
            MinWidth = 22,
            Height = 22,
            Padding = new Thickness(5, 0, 5, 0),
            IsHitTestVisible = false,
            Child = new TextBlock
            {
                Text = valor > 99 ? "99+" : valor.ToString(),
                FontFamily = M3.FonteDeTexto(600),
                FontSize = 11,
                Foreground = frente,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                IsTextScaleFactorEnabled = false,
            },
        };
    }

    /// Número numa cápsula (aviso dos cartões e das listas): 12 pt, peso 500, mínimo 20×20.
    public static FrameworkElement Pilula(string texto, Brush fundo, Brush frente) => new Border
    {
        Background = fundo,
        CornerRadius = new CornerRadius(10),
        MinWidth = 20,
        MinHeight = 20,
        Padding = new Thickness(4, 0, 4, 0),
        VerticalAlignment = VerticalAlignment.Center,
        Child = new TextBlock
        {
            Text = texto, FontFamily = M3.FonteDeTexto(500), FontSize = 12, Foreground = frente,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        },
    };

    /// Cartão ou painel de cantos grandes (`m3Superficie`).
    public static Border Superficie(UIElement conteudo, Brush? cor = null, double canto = M3.Canto.ExtraGrande, Thickness? preenchimento = null) => new()
    {
        Background = cor ?? M3.SurfaceContainer,
        CornerRadius = new CornerRadius(canto),
        Padding = preenchimento ?? new Thickness(0),
        Child = conteudo,
    };

    public static StackPanel Coluna(double espaco, params UIElement[] filhos)
    {
        var s = new StackPanel { Orientation = Orientation.Vertical, Spacing = espaco };
        foreach (var f in filhos) s.Children.Add(f);
        return s;
    }

    public static StackPanel Linha(double espaco, params UIElement[] filhos)
    {
        var s = new StackPanel { Orientation = Orientation.Horizontal, Spacing = espaco };
        foreach (var f in filhos) s.Children.Add(f);
        return s;
    }
}

/// As molas do Mac (`M3.Mola`) em durações do WinUI. As telas são remontadas a cada mudança de estado,
/// então o que muda de estado (selecionado, ligado, contador) lembra o estado anterior pela chave e
/// anima a partir dele quando nasce de novo. Com "Efeitos de animação" desligado no Windows (o
/// "reduzir movimento" do Mac), nada anima.
public static class Animacao
{
    // Uma mola com amortecimento 0,9 leva ~1,6× a "resposta" para assentar: 0,17 → 280 ms, 0,24 → 400 ms.
    public static readonly TimeSpan Rapida = TimeSpan.FromMilliseconds(280);
    public static readonly TimeSpan Padrao = TimeSpan.FromMilliseconds(400);
    public static readonly TimeSpan Efeito = TimeSpan.FromMilliseconds(380);

    private static readonly Dictionary<string, int> anteriores = new();
    private static readonly Windows.UI.ViewManagement.UISettings ajustes = new();

    public static bool Ligada { get { try { return ajustes.AnimationsEnabled; } catch { return true; } } }

    /// Guarda o estado de `chave` e devolve o anterior (null na primeira vez).
    public static int? Trocar(string? chave, int atual)
    {
        if (chave == null) return null;
        int? antes = anteriores.TryGetValue(chave, out var v) ? v : null;
        anteriores[chave] = atual;
        return antes;
    }

    /// Roda `acao` quando o elemento entra na tela (uma vez), já com o layout feito.
    public static void AoEntrar(FrameworkElement e, Action acao)
    {
        void Carregou(object s, RoutedEventArgs a) { e.Loaded -= Carregou; e.DispatcherQueue.TryEnqueue(() => acao()); }
        e.Loaded += Carregou;
    }

    /// Escala em torno do centro, com transição (o `ScaleTransform` não anima sozinho).
    public static void PrepararEscala(UIElement e, TimeSpan duracao)
    {
        if (e is FrameworkElement f)
            f.SizeChanged += (_, a) => f.CenterPoint = new System.Numerics.Vector3((float)a.NewSize.Width / 2, (float)a.NewSize.Height / 2, 0);
        if (Ligada) e.ScaleTransition = new Vector3Transition { Duration = duracao };
    }
}

/// Área clicável com a "camada de estado" do Material: véu de 8% no hover, 10% no clique, encolhe um
/// pouco ao apertar. Responde a mouse, toque e teclado (Enter e Espaço) e aparece como botão para o
/// leitor de tela.
public class Clicavel : Grid
{
    private readonly Border veu;
    private bool sobre, apertado;
    private bool ativo = true;
    public Action? AoClicar { get; set; }
    public double EscalaAoApertar { get; set; } = 0.97;

    public Clicavel(UIElement conteudo, Brush corDoConteudo, CornerRadius canto)
    {
        veu = new Border { CornerRadius = canto, Background = corDoConteudo, Opacity = 0, IsHitTestVisible = false };
        // `M3CamadaDeEstado`: o véu entra e sai com a mola de efeito; o aperto encolhe com a rápida.
        if (Animacao.Ligada) veu.OpacityTransition = new ScalarTransition { Duration = Animacao.Efeito };
        Children.Add(conteudo);
        Children.Add(veu);
        Background = M3.Transparente;
        CornerRadius = canto;
        IsTabStop = true;
        UseSystemFocusVisuals = true;
        Animacao.PrepararEscala(this, Animacao.Rapida);
        AutomationProperties.SetAccessibilityView(this, Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Control);
        ProtectedCursor = InputSystemCursor.Create(InputSystemCursorShape.Hand);
        PointerEntered += (_, _) => { sobre = true; Atualizar(); };
        PointerExited += (_, _) => { sobre = false; apertado = false; Atualizar(); };
        // Só o botão esquerdo clica (toque e caneta também). O direito fica para o menu de contexto: tratá-lo
        // como clique escolhia o cartão e redesenhava o painel antes de o menu abrir.
        PointerPressed += (_, e) =>
        {
            if (e.Pointer.PointerDeviceType == PointerDeviceType.Mouse && !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
            apertado = true;
            Atualizar();
        };
        PointerReleased += (_, e) =>
        {
            var era = apertado;
            apertado = false;
            Atualizar();
            if (era && ativo) AoClicar?.Invoke();
        };
        PointerCanceled += (_, _) => { apertado = false; Atualizar(); };
        KeyDown += (_, e) =>
        {
            if (!ativo || (e.Key != VirtualKey.Enter && e.Key != VirtualKey.Space)) return;
            e.Handled = true;
            AoClicar?.Invoke();
        };
    }

    public bool Ativo
    {
        get => ativo;
        set { ativo = value; Opacity = value ? 1 : 0.38; IsTabStop = value; Atualizar(); }
    }

    public void TrocarCorDoVeu(Brush cor) => veu.Background = cor;

    private void Atualizar()
    {
        veu.Opacity = !ativo ? 0 : apertado ? 0.10 : sobre ? 0.08 : 0;
        var s = (float)(apertado && ativo ? EscalaAoApertar : 1);
        Scale = new System.Numerics.Vector3(s, s, 1);
    }

    protected override Microsoft.UI.Xaml.Automation.Peers.AutomationPeer OnCreateAutomationPeer() => new PeerDeBotao(this);

    private sealed class PeerDeBotao : Microsoft.UI.Xaml.Automation.Peers.FrameworkElementAutomationPeer,
        Microsoft.UI.Xaml.Automation.Provider.IInvokeProvider
    {
        private readonly Clicavel dono;
        public PeerDeBotao(Clicavel dono) : base(dono) { this.dono = dono; }
        protected override Microsoft.UI.Xaml.Automation.Peers.AutomationControlType GetAutomationControlTypeCore() =>
            Microsoft.UI.Xaml.Automation.Peers.AutomationControlType.Button;
        protected override object? GetPatternCore(Microsoft.UI.Xaml.Automation.Peers.PatternInterface p) =>
            p == Microsoft.UI.Xaml.Automation.Peers.PatternInterface.Invoke ? this : base.GetPatternCore(p);
        public void Invoke() { if (dono.ativo) dono.AoClicar?.Invoke(); }
    }
}

public enum VarianteDoIcone { Padrao, Tonal, Preenchido, Perigo, Atencao }
public enum VarianteDoBotao { Preenchido, Tonal, Texto, Perigo, Contorno }

/// Botão de ícone do M3 Expressive (`M3BotaoDeIcone`): redondo; selecionado, fica preenchido e com
/// cantos menores; pode levar um contador no canto.
public sealed class BotaoDeIcone : Grid
{
    public BotaoDeIcone(string icone, Action acao, VarianteDoIcone variante = VarianteDoIcone.Tonal, double tamanho = 48,
        bool selecionado = false, int? contador = null, bool contadorNeutro = false, bool contadorDeAtencao = false,
        bool iconePreenchido = false, string ajuda = "", bool ativo = true)
    {
        (Brush Fundo, Brush Frente) Cores(bool sel) => sel ? (M3.Primary, M3.OnPrimary) : variante switch
        {
            VarianteDoIcone.Padrao => (M3.Transparente, M3.OnSurfaceVariant),
            VarianteDoIcone.Preenchido => (M3.Primary, M3.OnPrimary),
            VarianteDoIcone.Perigo => (M3.Danger, M3.OnDanger),
            VarianteDoIcone.Atencao => (M3.WarningContainer, M3.OnWarningContainer),
            _ => (M3.SurfaceContainerHighest, M3.OnSurface),
        };
        var (fundo, frente) = Cores(selecionado);
        var canto = new CornerRadius(selecionado ? tamanho * 0.3 : tamanho / 2);
        var forma = new Border
        {
            Width = tamanho, Height = tamanho, CornerRadius = canto, Background = fundo,
            Child = Ui.Icone(icone, tamanho * 0.46, selecionado || iconePreenchido, frente).Centro(),
        };
        // Selecionar preenche o fundo (e tirar a seleção esvazia) com a mola padrão, como no Mac.
        var chave = $"icone:{icone}|{variante}|{tamanho}";
        if (Animacao.Trocar(chave, selecionado ? 1 : 0) is { } antes && (antes == 1) != selecionado && Animacao.Ligada)
        {
            forma.Background = Cores(!selecionado).Fundo;
            Animacao.AoEntrar(forma, () =>
            {
                forma.BackgroundTransition = new BrushTransition { Duration = Animacao.Padrao };
                forma.Background = fundo;
            });
        }
        var clicavel = new Clicavel(forma, frente, canto) { AoClicar = acao, EscalaAoApertar = 0.94, Ativo = ativo };
        Children.Add(clicavel);
        var valorAntes = Animacao.Trocar("contador:" + chave, contador ?? 0);
        if (contador is > 0)
        {
            var selo = Ui.Contador(contador.Value, contadorNeutro, contadorDeAtencao);
            selo.HorizontalAlignment = HorizontalAlignment.Right;
            selo.VerticalAlignment = VerticalAlignment.Top;
            selo.Margin = new Thickness(0, -2, -4, 0);
            // O selo surge crescendo do nada e, quando o número muda, dá um pulo (mola rápida).
            if (valorAntes is { } v && v != contador && Animacao.Ligada)
            {
                var inicio = v == 0 ? 0.3f : 1.25f;
                selo.Scale = new System.Numerics.Vector3(inicio, inicio, 1);
                Animacao.PrepararEscala(selo, Animacao.Rapida);
                Animacao.AoEntrar(selo, () => selo.Scale = System.Numerics.Vector3.One);
            }
            Children.Add(selo);
        }
        clicavel.Ajuda(ajuda);
        ToolTipService.SetToolTip(this, string.IsNullOrEmpty(ajuda) ? null : ajuda);
    }
}

/// Botão em pílula (`M3Botao`).
public sealed class Botao : Grid
{
    public Clicavel Clicavel { get; }

    public Botao(string titulo, Action acao, string? icone = null, VarianteDoBotao variante = VarianteDoBotao.Preenchido,
        double altura = 40, double larguraMinima = 0, bool ativo = true)
    {
        var (fundo, frente, borda) = variante switch
        {
            VarianteDoBotao.Tonal => (M3.SecondaryContainer, M3.OnSecondaryContainer, null),
            VarianteDoBotao.Texto => (M3.Transparente, M3.Primary, null),
            VarianteDoBotao.Perigo => (M3.Danger, M3.OnDanger, null),
            VarianteDoBotao.Contorno => (M3.Transparente, M3.Primary, M3.OutlineVariant),
            _ => ((Brush)M3.Primary, (Brush)M3.OnPrimary, (Brush?)null),
        };
        var grande = altura >= 48;
        var conteudo = Ui.Linha(8);
        conteudo.HorizontalAlignment = HorizontalAlignment.Center;
        conteudo.VerticalAlignment = VerticalAlignment.Center;
        if (icone != null) conteudo.Children.Add(Ui.Icone(icone, grande ? 22 : 18, true, frente).Centro());
        var texto = Ui.Texto(titulo, Tipo.LabelLarge, frente, 500, grande ? 16 : 14).UmaLinha();
        texto.VerticalAlignment = VerticalAlignment.Center;
        conteudo.Children.Add(texto);
        var canto = new CornerRadius(altura / 2);
        var forma = new Border
        {
            Height = altura, MinWidth = larguraMinima, CornerRadius = canto, Background = fundo,
            BorderBrush = borda, BorderThickness = new Thickness(borda == null ? 0 : 1),
            Padding = new Thickness(grande ? 24 : 16, 0, grande ? 24 : 16, 0),
            Child = conteudo,
        };
        Clicavel = new Clicavel(forma, frente, canto) { AoClicar = acao, Ativo = ativo };
        Clicavel.Ajuda(titulo);
        ToolTipService.SetToolTip(Clicavel, null);
        Children.Add(Clicavel);
    }
}

/// Interruptor do Material 3 (`M3Interruptor`), só desenho: quem responde ao toque é a linha.
public sealed class Interruptor : Grid
{
    public Interruptor(bool ligado, string? chave = null)
    {
        Width = 52; Height = 32;
        var trilho = new Border
        {
            CornerRadius = new CornerRadius(16),
            Background = ligado ? M3.Primary : M3.SurfaceContainerHighest,
            BorderBrush = ligado ? M3.Transparente : M3.Outline,
            BorderThickness = new Thickness(2),
        };
        Children.Add(trilho);
        var polegar = new Border
        {
            Width = ligado ? 24 : 16, Height = ligado ? 24 : 16, CornerRadius = new CornerRadius(12),
            Background = ligado ? M3.OnPrimary : M3.Outline,
            HorizontalAlignment = ligado ? HorizontalAlignment.Right : HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(ligado ? 0 : 6, 0, ligado ? 4 : 0, 0),
        };
        if (ligado) polegar.Child = Ui.Icone("check", 16, false, M3.Primary).Centro();
        Children.Add(polegar);
        IsHitTestVisible = false;

        // Mudou desde a última vez: a bolinha sai de onde estava (centro em 14 desligada, 36 ligada, e
        // 16 ou 24 de diâmetro) e desliza até o lugar novo; o trilho troca de cor junto (mola padrão).
        if (Animacao.Trocar(chave == null ? null : "interruptor:" + chave, ligado ? 1 : 0) is { } antes && (antes == 1) != ligado && Animacao.Ligada)
        {
            var desloca = ligado ? -22f : 22f;
            var tamanho = ligado ? 16f / 24f : 24f / 16f;
            polegar.Translation = new System.Numerics.Vector3(desloca, 0, 0);
            polegar.Scale = new System.Numerics.Vector3(tamanho, tamanho, 1);
            trilho.Background = ligado ? M3.SurfaceContainerHighest : M3.Primary;
            Animacao.PrepararEscala(polegar, Animacao.Padrao);
            Animacao.AoEntrar(polegar, () =>
            {
                polegar.TranslationTransition = new Vector3Transition { Duration = Animacao.Padrao };
                trilho.BackgroundTransition = new BrushTransition { Duration = Animacao.Padrao };
                polegar.Translation = System.Numerics.Vector3.Zero;
                polegar.Scale = System.Numerics.Vector3.One;
                trilho.Background = ligado ? M3.Primary : M3.SurfaceContainerHighest;
            });
        }
    }
}

/// Item de lista com interruptor (`M3LinhaDeAlternancia`): a linha inteira liga e desliga.
public sealed class LinhaDeAlternancia : Grid
{
    public LinhaDeAlternancia(string titulo, bool ligado, Action<bool> mudar, string? legenda = null, string? icone = null)
    {
        var grade = new Grid { Padding = new Thickness(16, 8, 16, 8), ColumnSpacing = 12 };
        grade.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grade.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grade.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        if (icone != null) grade.Children.Add(Ui.Icone(icone, 24, false, M3.OnSurfaceVariant).Centro());
        var textos = Ui.Coluna(2, Ui.Texto(titulo, Tipo.TitleSmall, M3.OnSurface));
        if (legenda != null) textos.Children.Add(Ui.Texto(legenda, Tipo.BodySmall, M3.OnSurfaceVariant));
        textos.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(textos, 1);
        grade.Children.Add(textos);
        var chave = new Interruptor(ligado, titulo) { VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(chave, 2);
        grade.Children.Add(chave);
        var clicavel = new Clicavel(grade, M3.OnSurface, new CornerRadius(M3.Canto.Grande)) { AoClicar = () => mudar(!ligado), EscalaAoApertar = 1 };
        AutomationProperties.SetName(clicavel, titulo);
        AutomationProperties.SetItemStatus(clicavel, ligado ? "ligado" : "desligado");
        Margin = new Thickness(8, 0, 8, 0);
        Children.Add(clicavel);
    }
}

public static class Layout
{
    public static T Centro<T>(this T e) where T : FrameworkElement
    {
        e.HorizontalAlignment = HorizontalAlignment.Center;
        e.VerticalAlignment = VerticalAlignment.Center;
        return e;
    }

    public static T Topo<T>(this T e) where T : FrameworkElement { e.VerticalAlignment = VerticalAlignment.Top; return e; }
    public static T Coluna<T>(this T e, int coluna) where T : FrameworkElement { Grid.SetColumn(e, coluna); return e; }
    public static T NaLinha<T>(this T e, int linha) where T : FrameworkElement { Grid.SetRow(e, linha); return e; }

    public static Grid Grade(string colunas, string? linhas = null)
    {
        var g = new Grid();
        foreach (var c in colunas.Split(',', StringSplitOptions.RemoveEmptyEntries)) g.ColumnDefinitions.Add(new ColumnDefinition { Width = Medida(c) });
        if (linhas != null)
            foreach (var l in linhas.Split(',', StringSplitOptions.RemoveEmptyEntries)) g.RowDefinitions.Add(new RowDefinition { Height = Medida(l) });
        return g;
    }

    private static GridLength Medida(string s)
    {
        s = s.Trim();
        if (s == "auto") return GridLength.Auto;
        if (s.EndsWith('*')) return new GridLength(s.Length == 1 ? 1 : double.Parse(s[..^1], System.Globalization.CultureInfo.InvariantCulture), GridUnitType.Star);
        return new GridLength(double.Parse(s, System.Globalization.CultureInfo.InvariantCulture));
    }

    public static Grid Com(this Grid g, params FrameworkElement[] filhos)
    {
        foreach (var f in filhos) g.Children.Add(f);
        return g;
    }
}
