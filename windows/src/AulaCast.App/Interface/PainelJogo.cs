using AulaCast.Core;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using AulaCast.Core.Jogo;
using static AulaCast.Core.Jogo.JogoManagerService;

namespace AulaCast.App.Interface;

/// Painel do Vinte-e-um (`JogoPanelView`, ADR-013): liga e desliga o jogo e mostra, mesa a mesa, as cartas
/// da banca e de cada jogador, a aposta, o total e o estado. Setas e pontos trocam de mesa. Embaixo, os
/// lugares por mesa, a fila e o ranking de quem mais ganhou nesta transmissão.
public sealed class PainelJogo : IPainelLateral
{
    private readonly Contexto ctx;
    private MainViewModel Vm => ctx.Vm;
    private JogoManagerService Jogo => ctx.Vm.Jogo;
    private readonly StackPanel col = new() { Spacing = 12, Padding = new Thickness(16, 0, 16, 16) };
    /// Posição na lista de mesas (ordenada pelo número), não o número da mesa.
    private int mesaAtual;

    public FrameworkElement Raiz { get; }

    public PainelJogo(Contexto ctx)
    {
        this.ctx = ctx;
        Raiz = new ScrollViewer { Content = col };
        Atualizar();
    }

    private List<Mesa> Mesas => Jogo.Mesas.Values.OrderBy(m => m.Id).ToList();

    public void Atualizar()
    {
        col.Children.Clear();
        var interruptor = new LinhaDeAlternancia("Vinte-e-um", Jogo.Habilitado, Vm.DefinirJogoHabilitado, icone: "carta") { Margin = new Thickness(-8, 0, -8, 0) };
        if (!Vm.PodeLigarOJogo && !Jogo.Habilitado) { interruptor.IsHitTestVisible = false; interruptor.Opacity = 0.38; }
        col.Children.Add(interruptor);
        // Ao vivo o jogo fica desligado; na pausa dá para ligar, e ele acaba quando a transmissão volta.
        if (Vm.IsStreaming)
        {
            var t = Ui.Texto(Vm.IsPaused ? "Ligado na pausa, o jogo acaba quando a transmissão voltar" : "Para ligar o jogo, pause a transmissão", Tipo.BodySmall, M3.OnSurfaceVariant);
            t.TextWrapping = TextWrapping.Wrap;
            col.Children.Add(t);
        }
        // Desligado, só o interruptor: mesas, ajuste, fila e ranking são do jogo ligado.
        if (!Jogo.Habilitado) return;
        var mesas = Mesas;
        if (mesaAtual > Math.Max(0, mesas.Count - 1)) mesaAtual = Math.Max(0, mesas.Count - 1);
        col.Children.Add(mesas.Count == 0 ? SemMesas() : Carrossel(mesas));
        col.Children.Add(Cartao(LugaresPorMesa()));
        if (Jogo.TamanhoDaFila > 0) col.Children.Add(Cartao(FilaDeEspera()));
        col.Children.Add(Ranking());
    }

    // MARK: Mesas

    private static Border Feltro(UIElement conteudo, Thickness preenchimento) => new()
    {
        Background = M3.Pincel(Cores.Feltro),
        BorderBrush = M3.Pincel(Cores.FeltroBorda, 0.35),
        BorderThickness = new Thickness(2),
        CornerRadius = new CornerRadius(24),
        Padding = preenchimento,
        Child = conteudo,
    };

    private static FrameworkElement SemMesas()
    {
        var c = Ui.Coluna(8, Ui.Icone("carta", 32, false, M3.Pincel(Cores.TextoSuave)).Centro(), Ui.Texto("Nenhuma mesa jogando", Tipo.TitleSmall, M3.Pincel(Cores.Texto)).Centro());
        return Feltro(c, new Thickness(0, 24, 0, 24));
    }

    private FrameworkElement Carrossel(List<Mesa> lista)
    {
        var i = Math.Min(mesaAtual, lista.Count - 1);
        var c = Ui.Coluna(10, MesaVisao(lista[i]));
        if (lista.Count < 2) return c;
        var pontos = Ui.Linha(6);
        pontos.HorizontalAlignment = HorizontalAlignment.Center;
        for (var k = 0; k < lista.Count; k++)
        {
            var alvo = k;
            var ponto = new Rectangle { Width = k == i ? 20 : 8, Height = 8, RadiusX = 4, RadiusY = 4, Fill = k == i ? M3.Primary : M3.Pincel(M3.Hex(0x747775, 0x8E918F), 0.6), Margin = new Thickness(0, 6, 0, 6) };
            var b = new Clicavel(ponto, M3.OnSurface, new CornerRadius(4)) { EscalaAoApertar = 1, AoClicar = () => IrPara(alvo) };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(b, $"Mesa {lista[k].Id}");
            if (k == i) Microsoft.UI.Xaml.Automation.AutomationProperties.SetItemStatus(b, "Selecionada");
            pontos.Children.Add(b);
        }
        var meio = Ui.Coluna(6, pontos, Ui.Texto($"Mesa {i + 1} de {lista.Count}", Tipo.BodySmall, M3.OnSurfaceVariant).Centro());
        meio.VerticalAlignment = VerticalAlignment.Center;
        var linha = Layout.Grade("auto,*,auto").Com(
            BotaoRedondo("chevron_left", "Mesa anterior", i > 0, () => IrPara(i - 1)),
            meio.Coluna(1),
            BotaoRedondo("chevron_left", "Próxima mesa", i < lista.Count - 1, () => IrPara(i + 1), espelhado: true).Coluna(2));
        linha.ColumnSpacing = 8;
        c.Children.Add(linha);
        return c;
    }

    private void IrPara(int k)
    {
        if (k == mesaAtual || k < 0 || k >= Jogo.Mesas.Count) return;
        mesaAtual = k;
        Atualizar();
    }

    /// Botão de 40 num círculo `surfaceContainerHigh` (setas da mesa e os passos de lugares).
    private static FrameworkElement BotaoRedondo(string icone, string ajuda, bool ativo, Action acao, bool espelhado = false)
    {
        var ic = Ui.Icone(icone, 22, false, M3.OnSurface).Centro();
        if (espelhado) { ic.RenderTransformOrigin = new Windows.Foundation.Point(0.5, 0.5); ic.RenderTransform = new ScaleTransform { ScaleX = -1 }; }
        var b = new Clicavel(ic, M3.OnSurface, new CornerRadius(20)) { Width = 40, Height = 40, Background = M3.SurfaceContainerHigh, AoClicar = acao, Ativo = ativo };
        b.Ajuda(ajuda);
        return b;
    }

    private static string NomeDaFase(Fase f) => f switch
    {
        Fase.Apostando => "Apostas",
        Fase.Jogando => "Jogando",
        Fase.Banca => "Vez da banca",
        _ => "Fim da rodada",
    };

    private FrameworkElement MesaVisao(Mesa m)
    {
        var texto = M3.Pincel(Cores.Texto);
        var suave = M3.Pincel(Cores.TextoSuave);
        var fase = new Border { Background = M3.Pincel(0x000000, 0.28), CornerRadius = new CornerRadius(12), Height = 24, Padding = new Thickness(10, 0, 10, 0), Child = Ui.Texto(NomeDaFase(m.Fase), Tipo.LabelMedium, texto).Centro() };
        var titulo = Ui.Linha(8, Ui.Texto($"Mesa {m.Id}", Tipo.TitleMedium, texto), Ui.Texto($"rodada {m.Rodada}", Tipo.BodySmall, suave).Centro());
        var topo = Layout.Grade("*,auto").Com(titulo, fase.Coluna(1));

        var banca = Ui.Coluna(4);
        var rotulo = Ui.Texto("BANCA", Tipo.LabelSmall, suave).Centro();
        rotulo.CharacterSpacing = 55;
        banca.Children.Add(rotulo);
        if (m.Banca.Count == 0)
        {
            var t = Ui.Texto("Cartas saem depois das apostas", Tipo.BodySmall, suave);
            t.Height = Cartas.Altura;
            banca.Children.Add(t.Centro());
        }
        else
        {
            banca.Children.Add(Cartas.Leque(m.Banca, ocultarSegunda: !m.Revelada).Centro());
            banca.Children.Add(Ui.Texto(m.Revelada ? Regras.ValorDaMao(m.Banca).Rotulo : $"{m.Banca[0].Pontos} + ?", Tipo.BodySmall, texto).Centro());
        }
        var mensagem = new Border
        {
            Background = M3.Pincel(Cores.NaVez), CornerRadius = new CornerRadius(13), Height = 26, Padding = new Thickness(12, 0, 12, 0),
            HorizontalAlignment = HorizontalAlignment.Center,
            Child = Ui.Texto(m.Mensagem, Tipo.LabelMedium, M3.Pincel(Cores.NaVezTexto)).UmaLinha().Centro(),
        };
        var assentos = new Grid { ColumnSpacing = 8, RowSpacing = 8 };
        assentos.ColumnDefinitions.Add(new ColumnDefinition());
        assentos.ColumnDefinitions.Add(new ColumnDefinition());
        for (var k = 0; k < m.Assentos.Count; k++)
        {
            if (k % 2 == 0) assentos.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var a = AssentoVisao(m.Assentos[k], m.Fase == Fase.Jogando && m.Vez == k, m.Fase);
            Grid.SetColumn(a, k % 2);
            Grid.SetRow(a, k / 2);
            assentos.Children.Add(a);
        }
        var c = Ui.Coluna(10, topo, banca, mensagem, assentos);
        var f = Feltro(c, new Thickness(14));
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(f, $"Mesa {m.Id}, {NomeDaFase(m.Fase)}");
        return f;
    }

    private static FrameworkElement AssentoVisao(Assento a, bool naVez, Fase fase)
    {
        var (estado, fundo, frente) = Situacao(a, naVez, fase);
        var texto = M3.Pincel(Cores.Texto);
        var nome = Ui.Texto(a.Nome, Tipo.LabelLarge, texto).UmaLinha();
        nome.TextTrimming = TextTrimming.CharacterEllipsis;
        nome.VerticalAlignment = VerticalAlignment.Center;
        var ficha = new Ellipse { Width = 10, Height = 10, Fill = a.Aposta > 0 ? M3.Pincel(Cores.Ficha) : M3.Transparente, Stroke = M3.Pincel(0x000000, 0.25), StrokeThickness = 2 };
        var aposta = Ui.Linha(3, ficha.Centro(), Ui.Texto(a.Aposta > 0 ? a.Aposta.ToString() : "–", Tipo.LabelMedium, texto));
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(aposta, a.Aposta > 0 ? $"aposta {a.Aposta}" : "sem aposta");
        var topo = Layout.Grade("auto,*,auto").Com(AvatarDoJogo(a.Nome, a.PessoaId, 24), nome.Coluna(1), aposta.Coluna(2));
        topo.ColumnSpacing = 6;

        FrameworkElement cartas;
        if (a.Cartas.Count == 0)
        {
            var vazias = Ui.Linha(4);
            for (var k = 0; k < 2; k++)
                vazias.Children.Add(new Rectangle
                {
                    Width = Cartas.Largura, Height = Cartas.Altura, RadiusX = 5, RadiusY = 5,
                    Stroke = M3.Pincel(Cores.TextoSuave, 0.5), StrokeThickness = 1.5, StrokeDashArray = new DoubleCollection { 4 / 1.5, 3 / 1.5 },
                });
            cartas = vazias;
        }
        else cartas = Cartas.Leque(a.Cartas, false);

        var chip = new Border
        {
            Background = fundo, CornerRadius = new CornerRadius(11), Height = 22, Padding = new Thickness(8, 0, 8, 0),
            Child = Ui.Texto(estado, Tipo.LabelSmall, frente).UmaLinha().Centro(),
        };
        var total = Ui.Linha(6, Ui.Texto(a.Cartas.Count == 0 ? "–" : Regras.ValorDaMao(a.Cartas).Rotulo, Tipo.TitleMedium, M3.Pincel(0xFFFFFF)).UmaLinha(), chip);
        var c = Ui.Coluna(6, topo, cartas, total);
        return new Border
        {
            Background = M3.Pincel(0x000000, 0.26),
            BorderBrush = naVez ? M3.Pincel(Cores.NaVez) : M3.Transparente,
            BorderThickness = new Thickness(2),
            CornerRadius = new CornerRadius(16),
            Padding = new Thickness(10, 8, 10, 8),
            Opacity = a.Ausente ? 0.5 : 1,
            Child = c,
        };
    }

    /// Texto do estado do jogador e as cores do chip, iguais no tema claro e no escuro (a mesa é verde nos dois).
    private static (string, Brush, Brush) Situacao(Assento a, bool naVez, Fase fase)
    {
        (string, Brush, Brush) Neutro(string t) => (t, M3.Pincel(0xFFFFFF, 0.16), M3.Pincel(0xFFFFFF));
        (string, Brush, Brush) Apagado(string t) => (t, M3.Pincel(0x000000, 0.3), M3.Pincel(Cores.TextoSuave));
        (string, Brush, Brush) Cor(string t, uint f, uint x) => (t, M3.Pincel(f), M3.Pincel(x));
        if (a.Ausente || a.Estado == EstadoDoAssento.Saiu) return Neutro("Saiu");
        if (a.Castigo > 0) return Apagado("Espera a rodada");
        switch (fase)
        {
            case Fase.Apostando:
                return a.Aposta > 0 ? Neutro("Apostou") : Apagado("Apostando");
            case Fase.Fim:
                if (!a.Participa || a.Desfecho is not { } d) return Apagado("Fora da rodada");
                return d switch
                {
                    Desfecho.Blackjack => Cor($"Blackjack +{a.Delta}", Cores.Ouro, Cores.OuroTexto),
                    Desfecho.Vitoria => Cor($"Ganhou +{a.Delta}", Cores.Ganhou, Cores.GanhouTexto),
                    Desfecho.Empate => Neutro("Empate"),
                    Desfecho.Derrota => Cor($"Perdeu {Menos(a.Delta)}", Cores.Perdeu, Cores.PerdeuTexto),
                    _ => Cor($"Estourou {Menos(a.Delta)}", Cores.Estourou, Cores.EstourouTexto),
                };
            default:
                if (!a.Participa) return Apagado("Fora da rodada");
                if (naVez) return Cor("Na vez", Cores.NaVez, Cores.NaVezTexto);
                return a.Estado switch
                {
                    EstadoDoAssento.Blackjack => Cor("Blackjack", Cores.Ouro, Cores.OuroTexto),
                    EstadoDoAssento.Estourou => Cor("Estourou", Cores.Estourou, Cores.EstourouTexto),
                    EstadoDoAssento.Parou => Neutro("Parou"),
                    _ => Apagado("Aguardando"),
                };
        }
    }

    /// "−30" com o sinal de menos tipográfico (o hífen fica curto ao lado dos números).
    private static string Menos(int v) => v < 0 ? $"−{-v}" : v.ToString();

    // MARK: Lugares, fila e ranking

    private FrameworkElement LugaresPorMesa()
    {
        var numero = Ui.Texto(Jogo.Lugares.ToString(), Tipo.TitleLarge, M3.OnSurface);
        numero.Width = 24;
        numero.TextAlignment = TextAlignment.Center;
        numero.VerticalAlignment = VerticalAlignment.Center;
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(numero, $"{Jogo.Lugares} jogadores por mesa");
        var passos = Ui.Linha(12,
            BotaoRedondo("remove", "Menos um jogador por mesa", Jogo.Lugares > LugaresMin, () => Jogo.DefinirLugares(Jogo.Lugares - 1)),
            numero,
            BotaoRedondo("add", "Mais um jogador por mesa", Jogo.Lugares < LugaresMax, () => Jogo.DefinirLugares(Jogo.Lugares + 1)));
        var g = Layout.Grade("*,auto").Com(Ui.Texto("Jogadores por mesa", Tipo.TitleSmall, M3.OnSurface).UmaLinha().Centro().Esquerda(), passos.Coluna(1));
        g.Padding = new Thickness(16, 10, 16, 10);
        return g;
    }

    private FrameworkElement FilaDeEspera()
    {
        var avatares = new StackPanel { Orientation = Orientation.Horizontal, Spacing = -8, VerticalAlignment = VerticalAlignment.Center };
        foreach (var (id, nome) in Jogo.Fila.Take(4))
        {
            var av = AvatarDoJogo(nome, id, 28);
            avatares.Children.Add(new Border { CornerRadius = new CornerRadius(16), BorderBrush = M3.SurfaceContainer, BorderThickness = new Thickness(2), Child = av });
        }
        var g = Layout.Grade("auto,*,auto").Com(Ui.Icone("group", 22, false, M3.OnSurfaceVariant).Centro(),
            Ui.Texto($"{Jogo.TamanhoDaFila} na fila", Tipo.TitleSmall, M3.OnSurface).Centro().Esquerda().Coluna(1), avatares.Coluna(2));
        g.ColumnSpacing = 12;
        g.MinHeight = 56;
        g.Padding = new Thickness(16, 0, 16, 0);
        return g;
    }

    private FrameworkElement Ranking()
    {
        var ranking = Jogo.Resumo.Ranking;
        var cabeca = Layout.Grade("*,auto").Com(Ui.Texto("Ranking", Tipo.LabelLarge, M3.OnSurfaceVariant).Centro().Esquerda());
        if (ranking.Count > 0) cabeca.Children.Add(new Botao("Zerar ranking", Jogo.ZerarRanking, "refresh", VarianteDoBotao.Texto, 36).Coluna(1));
        cabeca.Padding = new Thickness(4, 8, 0, 0);
        var c = Ui.Coluna(8, cabeca);
        if (ranking.Count == 0) { c.Children.Add(Ui.Texto("Ninguém jogou ainda", Tipo.BodyMedium, M3.OnSurfaceVariant).Margem(4, 0, 0, 0)); return c; }
        var linhas = new StackPanel();
        foreach (var l in ranking.Take(10))
        {
            var pos = Ui.Texto(l.Posicao.ToString(), Tipo.LabelLarge, M3.OnSurfaceVariant);
            pos.Width = 20;
            var g = Layout.Grade("auto,auto,*,auto").Com(pos.Centro().Esquerda(), AvatarDoJogo(l.Nome, l.PessoaId, 32).Coluna(1),
                Ui.Texto(l.Nome, Tipo.BodyLarge, M3.OnSurface).UmaLinha().Centro().Esquerda().Coluna(2),
                Ui.Texto(l.Ganhos > 0 ? $"+{l.Ganhos}" : l.Ganhos.ToString(), Tipo.LabelLarge, l.Ganhos >= 0 ? M3.Tertiary : M3.Error).Centro().Coluna(3));
            g.ColumnSpacing = 12;
            g.Height = 52;
            g.Padding = new Thickness(16, 0, 16, 0);
            linhas.Children.Add(g);
        }
        c.Children.Add(Cartao(linhas));
        return c;
    }

    private static Border Cartao(UIElement conteudo) => new() { Background = M3.SurfaceContainer, CornerRadius = new CornerRadius(20), Child = conteudo };

    private static readonly uint[] CoresDeAvatar = { 0x004A77, 0x5B3A8C, 0x7A4A00, 0x7A2F4A, 0x0842A0, 0x3F5F00 };

    /// Avatar do jogo: a primeira letra num círculo escuro, cor escolhida pelo id (a mesma do Mac).
    private static FrameworkElement AvatarDoJogo(string nome, string id, double tamanho)
    {
        long soma = 0;
        foreach (var r in id.EnumerateRunes()) soma += r.Value;
        var g = new Grid { Width = tamanho, Height = tamanho };
        g.Children.Add(new Ellipse { Fill = M3.Pincel(CoresDeAvatar[soma % CoresDeAvatar.Length]) });
        var letra = nome.Length == 0 ? "" : Texto.Prefixo(nome, 1).ToUpperInvariant();
        g.Children.Add(new TextBlock
        {
            Text = letra, FontFamily = M3.FonteDeTexto(500), FontSize = tamanho * 0.45, Foreground = M3.Pincel(0xE3E3E3),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        });
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetAccessibilityView(g, Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw);
        return g;
    }

    /// Cores da mesa de feltro e dos chips: as mesmas no tema claro e no escuro.
    private static class Cores
    {
        public const uint Feltro = 0x0F5223, FeltroBorda = 0x6DD58C, Texto = 0xE7F6EC, TextoSuave = 0xC4EED0;
        public const uint NaVez = 0xA8C7FA, NaVezTexto = 0x062E6F, Ficha = 0xF6C453, Ouro = 0xF6C453, OuroTexto = 0x3A2A00;
        public const uint Ganhou = 0xC4EED0, GanhouTexto = 0x0F5223, Perdeu = 0xF2B8B5, PerdeuTexto = 0x601410;
        public const uint Estourou = 0x8C1D18, EstourouTexto = 0xF9DEDC;
    }
}

/// Cartas de baralho na mesa (`CartaNaMesa`): brancas com valor e naipe no canto, ou o verso azul.
public static class Cartas
{
    public const double Largura = 28, Altura = 38;

    public static string Simbolo(Naipe n) => n switch { Naipe.Espadas => "♠", Naipe.Copas => "♥", Naipe.Ouros => "♦", _ => "♣" };
    public static string NomeDoNaipe(Naipe n) => n switch { Naipe.Espadas => "espadas", Naipe.Copas => "copas", Naipe.Ouros => "ouros", _ => "paus" };

    /// Em leque, sobrepostas 10; a segunda da banca fica virada até a revelação.
    public static FrameworkElement Leque(IReadOnlyList<Carta> cartas, bool ocultarSegunda)
    {
        var p = new StackPanel { Orientation = Orientation.Horizontal, Spacing = -10, Height = Altura };
        for (var k = 0; k < cartas.Count; k++) p.Children.Add(Uma(k == 1 && ocultarSegunda ? null : cartas[k]));
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(p, string.Join(", ", cartas.Select((c, k) =>
            k == 1 && ocultarSegunda ? "carta virada" : $"{c.Valor} de {NomeDoNaipe(c.Naipe)}")));
        return p;
    }

    public static FrameworkElement Uma(Carta? carta)
    {
        var g = new Grid
        {
            Width = Largura, Height = Altura, CornerRadius = new CornerRadius(5),
            Shadow = new ThemeShadow(), Translation = new System.Numerics.Vector3(0, 0, 4),
        };
        if (carta is { } c)
        {
            g.Background = M3.Pincel(0xFAFAF7);
            var cor = M3.Pincel(c.Naipe is Naipe.Copas or Naipe.Ouros ? 0xC5221Fu : 0x1F1F1Fu);
            // Valor e naipe no canto, como no baralho: no leque, a carta de cima não os esconde.
            var canto = new StackPanel { Spacing = -1, Margin = new Thickness(3, 2, 0, 0), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
            canto.Children.Add(new TextBlock { Text = c.Valor, FontSize = 11, FontWeight = FontWeights.Bold, Foreground = cor, FontFamily = new FontFamily("Segoe UI") });
            canto.Children.Add(new TextBlock { Text = Simbolo(c.Naipe), FontSize = 11, Foreground = cor, FontFamily = new FontFamily("Segoe UI Symbol") });
            g.Children.Add(canto);
        }
        else
        {
            g.Background = M3.Pincel(0x0842A0);
            g.Children.Add(new Rectangle { Margin = new Thickness(3), RadiusX = 3, RadiusY = 3, Stroke = M3.Pincel(0xD3E3FD, 0.7), StrokeThickness = 1.5 });
        }
        return g;
    }
}
