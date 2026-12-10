using System.ComponentModel;
using AulaCast.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Shapes;

namespace AulaCast.App.Interface;

/// Uma área do painel lateral. Mantém os campos de texto vivos e refaz só o que mudou.
public interface IPainelLateral
{
    FrameworkElement Raiz { get; }
    void Atualizar();
}

/// Janela do anfitrião no desenho de uma chamada do Google Meet (`MainDashboardView`): um palco com o
/// que os participantes veem, a barra de controles embaixo e, à direita, um painel com uma área por vez.
public sealed class PainelPrincipal : Grid
{
    private readonly Contexto ctx;
    private MainViewModel Vm => ctx.Vm;
    private readonly Grid palco = new();
    private readonly Grid barra = new();
    private readonly Grid lateral = new() { Width = 360 };
    private readonly Grid camadas = new();
    private readonly Image imagemDoPalco = new() { Stretch = Stretch.Uniform };
    private IPainelLateral? painelAtual;
    private Aba abaDoPainel;
    private int mensagensVistas;
    private bool enderecoCopiado;
    private bool atualizacaoPendente;
    private TextBlock? cronometro;
    private ImageSource? previaDaFonte;
    private Panel? telaDaImagem;

    private Func<Aba, IPainelLateral>? criarPainel;
    /// Quem monta cada área. Trocar refaz a área aberta (o inicializador roda depois do construtor).
    public Func<Aba, IPainelLateral>? CriarPainel
    {
        get => criarPainel;
        set { criarPainel = value; painelAtual = null; AtualizarTudo(); }
    }

    public PainelPrincipal(Contexto ctx)
    {
        this.ctx = ctx;
        abaDoPainel = AbaExt.DeChave(ctx.Preferencias.AbaDoPainel);
        ctx.IrPara = IrPara;
        ctx.FecharPainel = FecharPainel;
        Background = M3.SurfaceContainerLow;
        RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        RowDefinitions.Add(new RowDefinition { Height = new GridLength(88) });

        var cima = Layout.Grade("*,auto").Com(palco, lateral.Coluna(1));
        cima.ColumnSpacing = 16;
        // Faixa dos botões da janela (minimizar, fechar), que ficam por cima, como no Mac.
        cima.Margin = new Thickness(16, 38, 16, 0);
        Children.Add(cima);
        barra.Margin = new Thickness(20, 0, 20, 0);
        Children.Add(barra.NaLinha(1));
        Grid.SetRowSpan(camadas, 2);
        Children.Add(camadas);
        aviso = new Snackbar(ctx);
        camadas.Children.Add(aviso);

        Vm.PropertyChanged += Mudou;
        ctx.Captura.PropertyChanged += Mudou;
        Vm.ClientManager.PropertyChanged += Mudou;
        Vm.Enquetes.PropertyChanged += Mudou;
        Vm.Jogo.PropertyChanged += Mudou;
        Loaded += (_, _) => Iniciar();
        Unloaded += (_, _) => Desligar();
        mensagensVistas = Vm.StudentMessagesReceived;
        AtualizarTudo();
    }

    // MARK: Estado

    private bool PainelAberto
    {
        get => ctx.Preferencias.PainelAberto;
        set { ctx.Preferencias.PainelAberto = value; ctx.Preferencias.Salvar(); AtualizarTudo(); }
    }

    private Aba AbaAtual
    {
        get => abaDoPainel;
        set { abaDoPainel = value; ctx.Preferencias.AbaDoPainel = value.Chave(); ctx.Preferencias.Salvar(); painelAtual = null; AtualizarTudo(); }
    }

    /// Avisa a janela quando o painel abre ou fecha (a largura mínima muda).
    public event Action<bool>? PainelMudou;
    private bool? painelAvisado;

    /// Solta os observadores e os laços (a tela foi refeita, por exemplo ao trocar o tema).
    public void Desligar()
    {
        parar?.Cancel();
        Vm.PropertyChanged -= Mudou;
        ctx.Captura.PropertyChanged -= Mudou;
        Vm.ClientManager.PropertyChanged -= Mudou;
        Vm.Enquetes.PropertyChanged -= Mudou;
        Vm.Jogo.PropertyChanged -= Mudou;
    }

    public void IrPara(Aba destino)
    {
        ctx.Preferencias.PainelAberto = true;
        AbaAtual = destino;
    }

    public void FecharPainel() => PainelAberto = false;
    public void AlternarPainel() => PainelAberto = !PainelAberto;

    private bool ChatVisivel => PainelAberto && AbaAtual == Aba.Chat;
    private int NaoLidas => Math.Max(0, Vm.StudentMessagesReceived - mensagensVistas);
    private int Maos => Vm.LinhasDosAlunos.Count(l => l.MaoLevantada);
    private int AvisosDasFerramentas => Maos + Vm.Enquetes.Abertas.Count;

    /// Abre a área pedida; se ela já está aberta, fecha o painel (como no Meet).
    private void Alternar(Aba destino)
    {
        if (PainelAberto && AbaAtual == destino) PainelAberto = false;
        else IrPara(destino);
    }

    private void AlternarFerramentas()
    {
        if (PainelAberto && AbaAtual.PertenceAFerramentas()) PainelAberto = false;
        else IrPara(Aba.Ferramentas);
    }

    private void Mudou(object? _, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.LatestPreviewImage)) { ctx.NaTela(() => _ = MostrarQuadro()); return; }
        if (atualizacaoPendente) return;
        atualizacaoPendente = true;
        ctx.NaTela(() =>
        {
            atualizacaoPendente = false;
            AtualizarTudo();
        });
    }

    public void AtualizarTudo()
    {
        if (ChatVisivel) mensagensVistas = Vm.StudentMessagesReceived;
        MontarPalco();
        MontarBarra();
        MontarLateral();
        MontarPerfil();
        aviso.Atualizar();
        if (painelAvisado != PainelAberto) { painelAvisado = PainelAberto; PainelMudou?.Invoke(PainelAberto); }
    }

    // MARK: Laços (prévia da fonte e cronômetro)

    private CancellationTokenSource? parar;

    private void Iniciar()
    {
        if (ctx.Estatico) return;
        parar = new CancellationTokenSource();
        var ct = parar.Token;
        var relogio = ctx.Fila.CreateTimer();
        relogio.Interval = TimeSpan.FromSeconds(1);
        relogio.Tick += (_, _) => { if (ct.IsCancellationRequested) relogio.Stop(); else AtualizarCronometro(); };
        relogio.Start();
        // Antes de transmitir, a prévia é a fonte escolhida, refeita a cada segundo, fora da tela.
        _ = Task.Run(async () =>
        {
            while (!ct.IsCancellationRequested)
            {
                var fonte = ctx.Captura.SelectedSource;
                if (!Vm.IsStreaming && fonte != null)
                {
                    var img = ctx.Miniatura(fonte);
                    ctx.NaTela(() =>
                    {
                        if (Vm.IsStreaming) return;
                        previaDaFonte = Imagens.DeBGRA(img);
                        if (telaDaImagem != null) imagemDoPalco.Source = previaDaFonte;
                        else MontarPalco();
                    });
                }
                try { await Task.Delay(1000, ct); } catch { return; }
            }
        });
    }

    private async Task MostrarQuadro()
    {
        var jpeg = Vm.LatestPreviewImage;
        var fonte = await Imagens.DeJpeg(jpeg);
        ctx.NaTela(() =>
        {
            if (!Vm.IsStreaming) return;
            imagemDoPalco.Source = fonte;
            if (telaDaImagem == null) MontarPalco();
        });
    }

    /// Prévia já pronta (modo de capturas do CI).
    public void DefinirPrevia(ImageSource? imagem) { previaDaFonte = imagem; imagemDoPalco.Source = imagem; MontarPalco(); }

    // MARK: Palco

    private void MontarPalco()
    {
        palco.Children.Clear();
        palco.RowDefinitions.Clear();
        palco.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        palco.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        palco.RowSpacing = 12;
        if (Vm.StreamErrorMessage is { } erro) palco.Children.Add(BannerDeErro(erro));

        var tela = new Grid { Background = M3.Palco, CornerRadius = new CornerRadius(M3.Canto.ExtraGrande) };
        var imagem = Vm.IsStreaming ? imagemDoPalco.Source : previaDaFonte;
        if (!Vm.IsStreaming) imagemDoPalco.Source = previaDaFonte;
        // O `Parent` do XAML pode vir nulo com a imagem ainda presa à tela antiga: a tela é guardada.
        telaDaImagem?.Children.Remove(imagemDoPalco);
        telaDaImagem = null;
        if (imagem != null) { tela.Children.Add(imagemDoPalco); telaDaImagem = tela; }
        else tela.Children.Add(PalcoVazio());
        if (Vm.IsStreaming && Vm.IsPaused)
        {
            var veu = new Grid { Background = M3.Pincel(0x000000, 0.55) };
            var branco = M3.Pincel(0xFFFFFF);
            var textos = Ui.Coluna(12,
                Ui.Icone("pause_circle", 48, true, branco).Centro(),
                Ui.Texto("Pausada", Tipo.TitleLarge, branco).Centro(),
                Ui.Texto("Os participantes veem a imagem congelada", Tipo.BodyMedium, branco).Centro());
            textos.Opacity = 1;
            ((FrameworkElement)textos.Children[2]).Opacity = 0.8;
            veu.Children.Add(textos.Centro());
            tela.Children.Add(veu);
        }
        palco.Children.Add(tela.NaLinha(1));
    }

    /// Nada para mostrar ainda: diz o que fazer e dá o caminho (estado vazio).
    private FrameworkElement PalcoVazio()
    {
        var col = Ui.Coluna(14,
            Ui.Icone("present_to_all", 48, false, M3.Pincel(0xBFBFBF)).Centro(),
            Ui.Texto(Vm.IsStreaming ? "Preparando a imagem…" : "Escolha o que os participantes vão ver", Tipo.TitleLarge, M3.Pincel(0xFFFFFF)).Centro());
        if (!Vm.IsStreaming) col.Children.Add(new Botao("Escolher tela", () => IrPara(Aba.Apresentar), "present_to_all", VarianteDoBotao.Tonal).Centro());
        return col.Centro();
    }

    /// A transmissão caiu sozinha ou falta autorização: banner do Material com as saídas possíveis.
    private FrameworkElement BannerDeErro(string mensagem)
    {
        var permissao = Vm.NeedsScreenRecordingPermission;
        var textos = Ui.Coluna(2,
            Ui.Texto(permissao ? "O AulaCast precisa de permissão para gravar a tela" : "Atenção", Tipo.TitleSmall, M3.OnErrorContainer),
            Ui.Texto(mensagem, Tipo.BodyMedium, M3.OnErrorContainer));
        var acoes = Ui.Linha(8);
        if (permissao)
        {
            acoes.Children.Add(new Botao("Reabrir o AulaCast", () => Sistema.Reabrir(Vm.AvisarFalhaAoReabrir)));
            acoes.Children.Add(new Botao("Abrir Configurações do Windows", Sistema.AbrirConfiguracoesDeCaptura, variante: VarianteDoBotao.Texto));
        }
        else acoes.Children.Add(new Botao("Fechar aviso", () => Vm.StreamErrorMessage = null));
        var grade = Layout.Grade("auto,*").Com(
            Ui.Icone("error", 24, true, M3.OnErrorContainer).Centro(),
            Ui.Coluna(12, textos, acoes).Coluna(1));
        grade.ColumnSpacing = 14;
        return Ui.Superficie(grade, M3.ErrorContainer, M3.Canto.Grande, new Thickness(20, 14, 20, 14));
    }

    // MARK: Barra de controles

    private void MontarBarra()
    {
        barra.Children.Clear();
        barra.ColumnDefinitions.Clear();
        barra.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        barra.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        barra.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        barra.ColumnSpacing = 16;
        var esquerda = EstadoEEndereco(compacto: false);
        var direita = BotoesDosPaineis();
        barra.Children.Add(esquerda);
        barra.Children.Add(ControlesDaAula().Coluna(1));
        barra.Children.Add(direita.Coluna(2));
        // O endereço nunca é cortado (é o que o anfitrião dita): faltando espaço, cede o rótulo do estado.
        barra.SizeChanged += (_, _) => AjustarEstado();
        void AjustarEstado()
        {
            if (barra.ColumnDefinitions.Count < 1 || barra.Children.Count == 0 || barra.Children[0] is not FrameworkElement atual) return;
            var disponivel = barra.ColumnDefinitions[0].ActualWidth;
            atual.Measure(new Windows.Foundation.Size(double.PositiveInfinity, 88));
            var compacto = atual.DesiredSize.Width > disponivel;
            if (compacto && atual.Tag is not "compacto")
            {
                barra.Children.RemoveAt(0);
                var novo = EstadoEEndereco(compacto: true);
                barra.Children.Insert(0, novo);
            }
        }
    }

    private enum EstadoDaAula { AoVivo, Pausada, Interrompida, SalaAberta, ForaDoAr }

    private EstadoDaAula Estado => Vm.IsStreaming ? (Vm.IsPaused ? EstadoDaAula.Pausada : EstadoDaAula.AoVivo)
        : Vm.IsSessionOpen ? EstadoDaAula.Interrompida : Vm.IsRoomOpen ? EstadoDaAula.SalaAberta : EstadoDaAula.ForaDoAr;

    private FrameworkElement EstadoEEndereco(bool compacto)
    {
        var linha = Ui.Linha(14, ChipDeEstado(compacto),
            new Rectangle { Width = 1, Height = 20, Fill = M3.OutlineVariant, VerticalAlignment = VerticalAlignment.Center });
        var endereco = Ui.Texto(Vm.DisplayAddress, Tipo.TitleMedium, M3.OnSurface, 500, 15).UmaLinha();
        endereco.IsTextSelectionEnabled = true;
        endereco.VerticalAlignment = VerticalAlignment.Center;
        endereco.FontFeatures();
        var copiar = new BotaoDeIcone(enderecoCopiado ? "check" : "content_copy", CopiarEndereco, VarianteDoIcone.Padrao, 36,
            ajuda: enderecoCopiado ? "Link copiado" : "Copiar o link dos participantes");
        linha.Children.Add(Ui.Linha(4, endereco, copiar));
        linha.VerticalAlignment = VerticalAlignment.Center;
        linha.HorizontalAlignment = HorizontalAlignment.Left;
        linha.Tag = compacto ? "compacto" : null;
        return linha;
    }

    private FrameworkElement ChipDeEstado(bool compacto)
    {
        var (fundo, frente, texto) = Estado switch
        {
            EstadoDaAula.AoVivo => (M3.TertiaryContainer, M3.OnTertiaryContainer, "Ao vivo"),
            EstadoDaAula.Pausada => (M3.WarningContainer, M3.OnWarningContainer, "Pausada"),
            EstadoDaAula.Interrompida => (M3.ErrorContainer, M3.OnErrorContainer, "Interrompida"),
            EstadoDaAula.SalaAberta => (M3.SecondaryContainer, M3.OnSecondaryContainer, "Sala aberta"),
            _ => (M3.SurfaceContainerHighest, M3.OnSurfaceVariant, "Fora do ar"),
        };
        var conteudo = Ui.Linha(8);
        conteudo.VerticalAlignment = VerticalAlignment.Center;
        if (Estado == EstadoDaAula.AoVivo) conteudo.Children.Add(Ponto(M3.Tertiary, pulsa: !ctx.Estatico));
        else conteudo.Children.Add(new Ellipse { Width = 8, Height = 8, Fill = frente, Opacity = 0.7, VerticalAlignment = VerticalAlignment.Center });
        if (!compacto) conteudo.Children.Add(Ui.Texto(texto, Tipo.LabelLarge, frente).UmaLinha().Centro());
        cronometro = null;
        if (Vm.IsStreaming && Vm.StreamStartedAt != null)
        {
            cronometro = Ui.Texto(TempoDecorrido(), Tipo.LabelLarge, frente, 500, 14).UmaLinha().Centro();
            cronometro.Opacity = 0.8;
            cronometro.FontFeatures();
            conteudo.Children.Add(cronometro);
        }
        var chip = new Border { Background = fundo, CornerRadius = new CornerRadius(18), Height = 36, Padding = new Thickness(14, 0, 14, 0), Child = conteudo };
        chip.VerticalAlignment = VerticalAlignment.Center;
        return chip.Ajuda(texto);
    }

    /// Como o `Text(_, style: .timer)` do SwiftUI: "0:05", "12:34", "1:02:03".
    private string TempoDecorrido()
    {
        if (Vm.StreamStartedAt is not { } inicio) return "";
        var t = ctx.Agora().ToUniversalTime() - inicio.ToUniversalTime();
        if (t < TimeSpan.Zero) t = TimeSpan.Zero;
        return t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{t.Minutes}:{t.Seconds:00}";
    }

    private void AtualizarCronometro()
    {
        if (cronometro != null) cronometro.Text = TempoDecorrido();
    }

    /// Ponto do "Ao vivo" que respira (opacidade de 1 a 0,3 em 1,2 s, ida e volta).
    private static FrameworkElement Ponto(Brush cor, bool pulsa)
    {
        var ponto = new Ellipse { Width = 8, Height = 8, Fill = cor, VerticalAlignment = VerticalAlignment.Center };
        if (!pulsa) return ponto;
        var animacao = new DoubleAnimation
        {
            From = 1, To = 0.3, Duration = TimeSpan.FromSeconds(1.2), AutoReverse = true,
            RepeatBehavior = RepeatBehavior.Forever, EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut },
        };
        var roteiro = new Storyboard { Children = { animacao } };
        Storyboard.SetTarget(animacao, ponto);
        Storyboard.SetTargetProperty(animacao, "Opacity");
        ponto.Loaded += (_, _) => roteiro.Begin();
        return ponto;
    }

    private void CopiarEndereco()
    {
        ctx.Copiar(Vm.ServerURLString);
        enderecoCopiado = true;
        MontarBarra();
        var t = ctx.Fila.CreateTimer();
        t.Interval = TimeSpan.FromSeconds(1.6);
        t.IsRepeating = false;
        t.Tick += (_, _) => { t.Stop(); enderecoCopiado = false; MontarBarra(); };
        t.Start();
    }

    /// Centro: apresentar, pausar, qualidade e a ação principal.
    private FrameworkElement ControlesDaAula()
    {
        var linha = Ui.Linha(12,
            new BotaoDeIcone("present_to_all", () => Alternar(Aba.Apresentar), selecionado: PainelAberto && AbaAtual == Aba.Apresentar, ajuda: "Escolher tela ou janela"),
            new BotaoDeIcone(Vm.IsPaused ? "play_arrow" : "pause", Vm.TogglePause, selecionado: Vm.IsPaused,
                ajuda: Vm.IsPaused ? "Retomar a transmissão" : "Pausar (os participantes veem a imagem congelada)", ativo: Vm.IsStreaming));
        BotaoDeIcone? qualidade = null;
        qualidade = new BotaoDeIcone("tune", () => AbrirQualidade(qualidade!), selecionado: qualidadeAberta, ajuda: "Qualidade da transmissão");
        linha.Children.Add(qualidade);
        if (Vm.IsStreaming)
            linha.Children.Add(new Botao("Encerrar transmissão", () => _ = Vm.StopStream(), "stop", VarianteDoBotao.Perigo, 48, 140).Ajuda("Encerrar transmissão"));
        else
            linha.Children.Add(new Botao("Iniciar transmissão", () => _ = Vm.StartStream(), "play_arrow", altura: 48, ativo: !(Vm.IsStarting || Vm.IsStopping)));
        linha.VerticalAlignment = VerticalAlignment.Center;
        return linha;
    }

    private bool qualidadeAberta;

    /// Popover ancorado no botão: fecha clicando fora ou com Esc; cada ajuste vale na hora.
    private void AbrirQualidade(FrameworkElement ancora)
    {
        var flyout = new Flyout
        {
            Content = Qualidade.Montar(ctx),
            Placement = FlyoutPlacementMode.Top,
            FlyoutPresenterStyle = Estilos.Popover(M3.SurfaceContainerHigh),
        };
        flyout.Closed += (_, _) => { qualidadeAberta = false; MontarBarra(); };
        qualidadeAberta = true;
        MontarBarra();
        // O botão foi refeito: ancora no novo, que está no mesmo lugar.
        var novo = ((StackPanel)barra.Children[1]).Children[2] as FrameworkElement ?? ancora;
        flyout.ShowAt(novo);
    }

    /// Direita: chat (com não lidas) e Ferramentas (com mãos levantadas e enquetes abertas).
    private FrameworkElement BotoesDosPaineis()
    {
        var naoLidas = NaoLidas;
        var maos = Maos;
        var avisos = AvisosDasFerramentas;
        var linha = Ui.Linha(8,
            new BotaoDeIcone("chat", () => Alternar(Aba.Chat), VarianteDoIcone.Padrao, selecionado: ChatVisivel, contador: naoLidas,
                ajuda: naoLidas > 0 ? $"Chat — {(naoLidas == 1 ? "1 mensagem nova" : $"{naoLidas} mensagens novas")}" : "Chat"),
            new BotaoDeIcone("apps", AlternarFerramentas, VarianteDoIcone.Padrao, selecionado: PainelAberto && AbaAtual.PertenceAFerramentas(),
                contador: avisos > 0 ? avisos : null, contadorNeutro: maos == 0, contadorDeAtencao: maos > 0, ajuda: "Ferramentas"));
        linha.HorizontalAlignment = HorizontalAlignment.Right;
        linha.VerticalAlignment = VerticalAlignment.Center;
        return linha;
    }

    // MARK: Painel lateral

    private void MontarLateral()
    {
        lateral.Visibility = PainelAberto ? Visibility.Visible : Visibility.Collapsed;
        if (!PainelAberto) { painelAtual = null; lateral.Children.Clear(); return; }
        if (painelAtual == null)
        {
            painelAtual = CriarPainel?.Invoke(AbaAtual) ?? new PainelEmBreve(AbaAtual);
            lateral.Children.Clear();
            var grade = Layout.Grade("*", "auto,*");
            if (AbaAtual != Aba.Enquete)
                grade.Children.Add(Cabecalho(AbaAtual.Titulo(), AbaAtual.EhFerramenta() ? () => IrPara(Aba.Ferramentas) : null, FecharPainel));
            grade.Children.Add(painelAtual.Raiz.NaLinha(1));
            lateral.Children.Add(new Border { Background = M3.Surface, CornerRadius = new CornerRadius(M3.Canto.ExtraGrande), Child = grade });
        }
        else painelAtual.Atualizar();
    }

    /// Título do painel e fechar; com `voltar`, uma seta à esquerda (`CabecalhoDoPainel`).
    public static FrameworkElement Cabecalho(string titulo, Action? voltar, Action fechar)
    {
        var grade = Layout.Grade("auto,*,auto");
        grade.ColumnSpacing = 4;
        grade.Padding = new Thickness(voltar == null ? 24 : 12, 12, 12, 4);
        if (voltar != null)
        {
            var seta = new BotaoDeIcone("arrow_forward", voltar, VarianteDoIcone.Padrao, 40, ajuda: "Voltar")
            {
                RenderTransform = new RotateTransform { Angle = 180 }, RenderTransformOrigin = new Windows.Foundation.Point(0.5, 0.5),
            };
            grade.Children.Add(seta);
        }
        grade.Children.Add(Ui.Texto(titulo, Tipo.TitleLarge, M3.OnSurface).UmaLinha().Coluna(1).Centro().Esquerda());
        grade.Children.Add(new BotaoDeIcone("close", fechar, VarianteDoIcone.Padrao, 40, ajuda: "Fechar o painel (Ctrl+Alt+I)").Coluna(2));
        return grade;
    }

    // MARK: Camadas (perfil do participante e avisos)

    public void PorCamada(FrameworkElement camada) => camadas.Children.Add(camada);

    // MARK: Perfil do participante (por cima de tudo)

    private readonly Snackbar aviso;
    private PerfilDoParticipante? perfil;
    private string? perfilDe;

    private void MontarPerfil()
    {
        var id = Vm.AlunoAberto;
        if (id == perfilDe) return;
        if (perfil != null) camadas.Children.Remove(perfil);
        perfil = null;
        perfilDe = id;
        if (id == null) return;
        perfil = new PerfilDoParticipante(ctx, id);
        camadas.Children.Insert(0, perfil);   // o aviso fica por cima, como no Mac
    }
}

/// Área ainda sem tela própria (só durante o port).
internal sealed class PainelEmBreve : IPainelLateral
{
    public FrameworkElement Raiz { get; }
    public PainelEmBreve(Aba aba) { Raiz = Ui.Texto(aba.Titulo(), Tipo.BodyMedium, M3.OnSurfaceVariant).Margem(24); }
    public void Atualizar() { }
}

public static class Estilos
{
    /// Fundo do popover (`.popover` do Mac) sem o cromo do Fluent.
    public static Style Popover(Brush fundo)
    {
        var s = new Style(typeof(FlyoutPresenter));
        s.Setters.Add(new Setter(Control.BackgroundProperty, fundo));
        s.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(0)));
        s.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(0)));
        s.Setters.Add(new Setter(Control.CornerRadiusProperty, new CornerRadius(M3.Canto.Grande)));
        s.Setters.Add(new Setter(FrameworkElement.MaxWidthProperty, 800.0));
        return s;
    }

    public static T Esquerda<T>(this T e) where T : FrameworkElement { e.HorizontalAlignment = HorizontalAlignment.Left; return e; }

    /// Algarismos de largura igual (o `.monospacedDigit()` do Mac).
    public static void FontFeatures(this TextBlock t) => Microsoft.UI.Xaml.Documents.Typography.SetNumeralAlignment(t, FontNumeralAlignment.Tabular);
}
