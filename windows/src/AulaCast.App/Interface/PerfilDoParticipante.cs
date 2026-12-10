using AulaCast.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;
using Windows.System;

namespace AulaCast.App.Interface;

/// Pop-up com o tempo de um participante na transmissão (`StudentDetailOverlay`, RF-20), centrado sobre a
/// janela. Só existe enquanto aberto: o relógio de 1 s para junto com ele.
public sealed class PerfilDoParticipante : Grid
{
    private readonly Contexto ctx;
    private readonly string pessoaId;
    private readonly ContentControl conteudo = new() { HorizontalContentAlignment = HorizontalAlignment.Stretch };
    private readonly DispatcherQueueTimerSeguro? relogio;
    private bool nomesAbertos;
    private OndaDeProgresso? onda;

    public PerfilDoParticipante(Contexto ctx, string pessoaId)
    {
        this.ctx = ctx;
        this.pessoaId = pessoaId;
        var veu = new Grid { Background = M3.Pincel(0x000000, 0.32) };
        veu.Tapped += (_, _) => Fechar();
        Children.Add(veu);

        var cartao = new Border
        {
            Width = 380,
            Background = M3.Surface,
            CornerRadius = new CornerRadius(M3.Canto.ExtraGrande),
            BorderBrush = M3.Pincel(M3.Hex(0xC4C7C5, 0x444746), 0.6),
            BorderThickness = new Thickness(1),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Child = conteudo,
            Shadow = new ThemeShadow(),
            Translation = new System.Numerics.Vector3(0, 0, 32),
        };
        Children.Add(cartao);
        var esc = new KeyboardAccelerator { Key = VirtualKey.Escape };
        esc.Invoked += (_, e) => { e.Handled = true; Fechar(); };
        KeyboardAccelerators.Add(esc);

        Montar();
        // Um quadro por segundo basta: os números só mudam em segundos.
        if (!ctx.Estatico) relogio = new DispatcherQueueTimerSeguro(ctx, TimeSpan.FromSeconds(1), Montar);
        Unloaded += (_, _) => { relogio?.Parar(); onda?.Parar(); };
        if (!ctx.Estatico)
        {
            Opacity = 0;
            cartao.RenderTransformOrigin = new Point(0.5, 0.5);
            cartao.RenderTransform = new ScaleTransform { ScaleX = 0.92, ScaleY = 0.92 };
            Loaded += (_, _) =>
            {
                var sb = new Storyboard();
                Animacoes.Para(sb, this, "Opacity", 1, M3.Mola.Rapida);
                Animacoes.Para(sb, cartao, "(UIElement.RenderTransform).(ScaleTransform.ScaleX)", 1, M3.Mola.Lenta);
                Animacoes.Para(sb, cartao, "(UIElement.RenderTransform).(ScaleTransform.ScaleY)", 1, M3.Mola.Lenta);
                sb.Begin();
                Focus(FocusState.Programmatic);
            };
        }
    }

    private void Fechar() => ctx.Vm.AlunoAberto = null;

    private void Montar()
    {
        var r = ctx.Vm.Ledger.ResumoDaPessoa(pessoaId, ctx.Agora());
        if (r == null) { conteudo.Content = null; return; }
        var nome = r.Nome ?? "Participante";
        var porcentagem = (int)Math.Round(r.FracaoAVista * 100, MidpointRounding.AwayFromZero);

        var nomes = Ui.Coluna(0, Ui.Texto(nome, Tipo.TitleMedium, M3.OnSurface).UmaLinha(),
            Ui.Texto($"IP {r.Ip} · entrou às {r.EntrouAs:HH:mm}", Tipo.BodyMedium, M3.OnSurfaceVariant).UmaLinha());
        nomes.VerticalAlignment = VerticalAlignment.Center;
        var topo = Layout.Grade("auto,*,auto").Com(Avatar.DeIniciais(nome), nomes.Coluna(1),
            new BotaoDeIcone("close", Fechar, VarianteDoIcone.Padrao, 40, ajuda: "Fechar").Coluna(2));
        topo.ColumnSpacing = 14;

        var destaques = Layout.Grade("*,*").Com(Destaque("Na transmissão", Duracao.Formatar(r.NaAula)),
            Destaque("Vendo a transmissão", Duracao.Formatar(r.AVista)).Coluna(1));
        destaques.ColumnSpacing = 16;

        onda?.Parar();
        onda = new OndaDeProgresso(r.FracaoAVista, animada: !ctx.Estatico) { Height = 12 };
        var progresso = Ui.Coluna(6, onda, Ui.Texto($"{porcentagem}% do tempo vendo a transmissão", Tipo.LabelLarge, M3.OnSurfaceVariant));
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(progresso, $"Vendo a transmissão em {porcentagem}% do tempo");

        var linhas = Ui.Coluna(0,
            Linha("Saídas (aba ou janela)", r.Saidas.ToString()),
            Linha("Maior tempo seguido", Duracao.Formatar(r.MaiorTrecho)),
            Linha("Desconexões e voltas", r.Desconexoes.ToString()));
        if (r.Conexoes.Count > 1) linhas.Children.Add(NomesUsados(AtivasPrimeiro(r.Conexoes)));

        var col = Ui.Coluna(20, topo, destaques, progresso, linhas);
        col.Padding = new Thickness(24);
        conteudo.Content = col;
    }

    /// Conectadas primeiro, pela hora de entrada; depois as que saíram, a mais recente em cima.
    public static List<ConexaoDaPessoa> AtivasPrimeiro(IEnumerable<ConexaoDaPessoa> lista) =>
        lista.Where(c => c.Ativa).OrderBy(c => c.EntrouAs)
            .Concat(lista.Where(c => !c.Ativa).OrderByDescending(c => c.EntrouAs)).ToList();

    private const int LimiteSemRolagem = 4;
    private const double AlturaComRolagem = 4 * 48;

    /// Última linha: "Nomes usados (N)" expande uma linha do tempo, do primeiro nome ao atual.
    private FrameworkElement NomesUsados(List<ConexaoDaPessoa> nomes)
    {
        var seta = Ui.Icone("chevron_right", 22, false, M3.OnSurfaceVariant);
        seta.RenderTransformOrigin = new Point(0.5, 0.5);
        seta.RenderTransform = new RotateTransform { Angle = nomesAbertos ? -90 : 90 };
        var cabecalho = Layout.Grade("*,auto").Com(Ui.Texto($"Nomes usados ({nomes.Count})", Tipo.BodyMedium, M3.OnSurfaceVariant), seta.Coluna(1));
        cabecalho.Padding = new Thickness(0, 10, 0, 10);
        var botao = new Clicavel(cabecalho, M3.OnSurface, new CornerRadius(0)) { AoClicar = () => { nomesAbertos = !nomesAbertos; Montar(); } };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetItemStatus(botao, nomesAbertos ? "Expandido" : "Recolhido");
        var col = Ui.Coluna(0, Ui.Divisor(), botao);
        if (nomesAbertos)
        {
            var lista = new StackPanel { Spacing = 12, Padding = new Thickness(0, 4, 0, 0) };
            for (var i = 0; i < nomes.Count; i++) lista.Children.Add(ItemDaLinhaDoTempo(nomes[i], i == nomes.Count - 1));
            col.Children.Add(nomes.Count > LimiteSemRolagem ? new ScrollViewer { Content = lista, Height = AlturaComRolagem } : lista);
        }
        return col;
    }

    private FrameworkElement ItemDaLinhaDoTempo(ConexaoDaPessoa n, bool ultimo)
    {
        var detalhe = string.Join(" · ", new[] { $"entrou às {n.EntrouAs:HH:mm}", n.Descricao }.Where(s => s != null));
        var textos = Ui.Coluna(2, Ui.Texto(n.Nome, Tipo.TitleSmall, M3.OnSurface).UmaLinha(), Ui.Texto(detalhe, Tipo.BodySmall, M3.OnSurfaceVariant));
        var ponto = PontoDeConexao(n.Ativa, n.Visivel);
        ponto.Margin = new Thickness(0, 5, 0, 0);
        ponto.VerticalAlignment = VerticalAlignment.Top;
        var grade = Layout.Grade("auto,*").Com(ponto, textos.Coluna(1));
        grade.ColumnSpacing = 12;
        if (!ultimo)
        {
            // O conector desce até o próximo ponto (o item mais os 12 de vão).
            var conector = new Rectangle { Width = 2, Fill = M3.OutlineVariant, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(3, 13, 0, -12) };
            Grid.SetColumnSpan(conector, 1);
            grade.Children.Insert(0, conector);
        }
        return grade;
    }

    /// Bolinha da conexão: azul que respira (conectada e olhando), azul parado e mais claro (em outra
    /// aba) e vazia (saiu). Todas com 8 de diâmetro; o pulso é só a opacidade, de 1 a 0,3 em 1,2 s.
    private FrameworkElement PontoDeConexao(bool ativa, bool olhando)
    {
        if (ativa && olhando)
        {
            var e = new Ellipse { Width = 8, Height = 8, Fill = M3.Primary };
            if (!ctx.Estatico && Animacoes.Ligadas)
                e.Loaded += (_, _) =>
                {
                    var sb = new Storyboard { RepeatBehavior = RepeatBehavior.Forever, AutoReverse = true };
                    var a = new DoubleAnimation { From = 1, To = 0.3, Duration = TimeSpan.FromSeconds(1.2), EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } };
                    Storyboard.SetTarget(a, e);
                    Storyboard.SetTargetProperty(a, "Opacity");
                    sb.Children.Add(a);
                    sb.Begin();
                };
            return e;
        }
        if (ativa) return new Ellipse { Width = 8, Height = 8, Fill = M3.Primary, Opacity = 0.45 };
        return new Ellipse { Width = 8, Height = 8, Fill = M3.Surface, Stroke = M3.Outline, StrokeThickness = 1.5 };
    }

    private static FrameworkElement Destaque(string titulo, string valor)
    {
        var v = Ui.Texto(valor, Tipo.BodyLarge, M3.OnSurface, 500, 24).UmaLinha();
        v.FontFeatures();
        var col = Ui.Coluna(2, Ui.Texto(titulo, Tipo.LabelLarge, M3.OnSurfaceVariant), new Viewbox { Child = v, StretchDirection = StretchDirection.DownOnly, HorizontalAlignment = HorizontalAlignment.Left });
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(col, $"{titulo}: {valor}");
        return col;
    }

    private static FrameworkElement Linha(string titulo, string valor)
    {
        var v = Ui.Texto(valor, Tipo.TitleSmall, M3.OnSurface);
        v.FontFeatures();
        var g = Layout.Grade("*,auto").Com(Ui.Texto(titulo, Tipo.BodyMedium, M3.OnSurfaceVariant), v.Coluna(1));
        g.Padding = new Thickness(0, 10, 0, 10);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(g, $"{titulo}: {valor}");
        return g;
    }
}

/// Barra de progresso linear ondulada do M3 Expressive (`WavyProgress`): a parte feita é uma onda
/// que anda devagar (30 quadros por segundo); o resto, uma linha reta. Parada sem animações no sistema.
public sealed class OndaDeProgresso : Grid
{
    private readonly double fracao;
    private readonly Microsoft.UI.Xaml.Shapes.Path resto = new() { Stroke = M3.OutlineVariant, StrokeThickness = 4, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
    private readonly Microsoft.UI.Xaml.Shapes.Path feito = new() { Stroke = M3.Primary, StrokeThickness = 4, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round };
    private DispatcherQueueTimerSeguro? laco;
    private readonly DateTime inicio = DateTime.Now;

    public OndaDeProgresso(double fracao, bool animada)
    {
        this.fracao = Math.Clamp(fracao, 0, 1);
        Children.Add(resto);
        Children.Add(feito);
        SizeChanged += (_, _) => Desenhar(Fase());
        if (animada && Animacoes.Ligadas)
            Loaded += (_, _) => laco ??= new DispatcherQueueTimerSeguro(DispatcherQueue, TimeSpan.FromSeconds(1.0 / 30), () => Desenhar(Fase()));
        Unloaded += (_, _) => Parar();
    }

    public void Parar() { laco?.Parar(); laco = null; }

    private double Fase() => laco == null ? 0 : (DateTime.Now - inicio).TotalSeconds * 2;

    private void Desenhar(double fase)
    {
        var largura = ActualWidth;
        var meio = ActualHeight / 2;
        if (largura <= 0) return;
        var x0 = largura * fracao;
        // Pequeno vão depois da onda, como no indicador do M3.
        var reta = new PathGeometry();
        if (fracao < 1)
        {
            var f = new PathFigure { StartPoint = new Point(Math.Min(x0 + 8, largura), meio) };
            f.Segments.Add(new LineSegment { Point = new Point(largura, meio) });
            reta.Figures.Add(f);
        }
        resto.Data = reta;
        var onda = new PathGeometry();
        if (x0 > 0)
        {
            const double amplitude = 3, comprimento = 22;
            double Y(double x, double ganho) => meio + amplitude * ganho * Math.Sin(fase - x / comprimento * 2 * Math.PI);
            var f = new PathFigure { StartPoint = new Point(0, Y(0, 0)) };
            var linha = new PolyLineSegment();
            for (double x = 0; x < x0;)
            {
                x = Math.Min(x + 2, x0);
                // A amplitude cresce nos primeiros pixels para a onda nascer da ponta.
                linha.Points.Add(new Point(x, Y(x, Math.Min(1, x / 12))));
            }
            f.Segments.Add(linha);
            onda.Figures.Add(f);
        }
        feito.Data = onda;
    }
}

/// Temporizador da fila da tela que se repete até `Parar()`.
public sealed class DispatcherQueueTimerSeguro
{
    private readonly Microsoft.UI.Dispatching.DispatcherQueueTimer t;

    public DispatcherQueueTimerSeguro(Contexto ctx, TimeSpan intervalo, Action acao) : this(ctx.Fila, intervalo, acao) { }

    public DispatcherQueueTimerSeguro(Microsoft.UI.Dispatching.DispatcherQueue fila, TimeSpan intervalo, Action acao)
    {
        t = fila.CreateTimer();
        t.Interval = intervalo;
        t.IsRepeating = true;
        t.Tick += (_, _) => acao();
        t.Start();
    }

    public void Parar() => t.Stop();
}

/// Animações do XAML com as durações do M3 (`M3.Mola`). Desligadas quando o Windows pede menos
/// movimento (Configurações > Acessibilidade > Efeitos visuais), como o "Reduzir movimento" do Mac.
public static class Animacoes
{
    public static bool Ligadas
    {
        get { try { return new Windows.UI.ViewManagement.UISettings().AnimationsEnabled; } catch { return true; } }
    }

    public static void Para(Storyboard sb, DependencyObject alvo, string propriedade, double valor, TimeSpan duracao)
    {
        var a = new DoubleAnimation
        {
            To = valor,
            Duration = Ligadas ? duracao : TimeSpan.Zero,
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
        };
        Storyboard.SetTarget(a, alvo);
        Storyboard.SetTargetProperty(a, propriedade);
        sb.Children.Add(a);
    }
}
