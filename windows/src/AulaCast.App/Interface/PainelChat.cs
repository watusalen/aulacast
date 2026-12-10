using AulaCast.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace AulaCast.App.Interface;

/// Chat do anfitrião (`ChatPanelView`), no desenho do chat do Meet: quem pode escrever no topo, a
/// mensagem fixada, mensagens sem balão (nome, hora e texto) e o campo em pílula embaixo.
public sealed class PainelChat : IPainelLateral
{
    private readonly Contexto ctx;
    private MainViewModel Vm => ctx.Vm;
    private readonly Grid raiz = Layout.Grade("*", "auto,auto,auto,*,auto");
    private readonly StackPanel topo = new();
    private readonly ContentControl fixada = new() { HorizontalContentAlignment = HorizontalAlignment.Stretch };
    private readonly ContentControl lista = new() { HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch };
    private readonly TextBox campo;
    private readonly Grid botaoEnviar = new();
    private ScrollViewer? rolagem;
    private int quantasMostradas = -1;
    private string? fixadaMostrada = "-";

    public FrameworkElement Raiz => raiz;

    public PainelChat(Contexto ctx)
    {
        this.ctx = ctx;
        raiz.Children.Add(topo);
        raiz.Children.Add(Ui.Divisor(16).Margem(16, 6, 16, 0).NaLinha(1));
        raiz.Children.Add(fixada.NaLinha(2));
        raiz.Children.Add(lista.NaLinha(3));

        campo = Campos.Texto("Mensagem para todos os participantes", Tipo.BodyLarge);
        campo.KeyDown += (_, e) => { if (e.Key == VirtualKey.Enter) { e.Handled = true; Enviar(); } };
        campo.TextChanged += (_, _) => MontarBotao();
        var pilula = Layout.Grade("*,auto").Com(campo, botaoEnviar.Coluna(1));
        pilula.Padding = new Thickness(20, 0, 4, 0);
        pilula.Height = 48;
        raiz.Children.Add(new Border
        {
            Background = M3.SurfaceContainerHigh, CornerRadius = new CornerRadius(24), Margin = new Thickness(16), Child = pilula,
        }.NaLinha(4));
        MontarBotao();
        Atualizar();
    }

    private bool TemTexto => !string.IsNullOrWhiteSpace(campo.Text);

    private void MontarBotao()
    {
        botaoEnviar.Children.Clear();
        botaoEnviar.Children.Add(new BotaoDeIcone("chevron_right", Enviar, TemTexto ? VarianteDoIcone.Preenchido : VarianteDoIcone.Padrao, 40,
            ajuda: "Enviar", ativo: TemTexto) { VerticalAlignment = VerticalAlignment.Center });
    }

    private void Enviar()
    {
        if (!TemTexto) return;
        Vm.SendProfMessage(campo.Text);
        campo.Text = "";
    }

    public void Atualizar()
    {
        topo.Children.Clear();
        topo.Children.Add(new LinhaDeAlternancia("Participantes podem escrever", Vm.IsChatEnabled, v => Vm.IsChatEnabled = v,
            Vm.IsChatEnabled ? "O campo de mensagem aparece para os participantes" : "O campo fica inativo na tela dos participantes"));
        var segunda = new LinhaDeAlternancia("Participantes veem as mensagens uns dos outros", Vm.IsStudentChatVisibleToClass,
            v => Vm.IsStudentChatVisibleToClass = v,
            Vm.IsStudentChatVisibleToClass ? "As mensagens dos participantes vão para todos, além de você" : "As mensagens dos participantes chegam só para você");
        if (!Vm.IsChatEnabled) { segunda.IsHitTestVisible = false; segunda.Opacity = 0.38; }
        topo.Children.Add(segunda);

        var fixadaAgora = Vm.ChatManager.PinnedMessage;
        if (fixadaAgora?.Id != fixadaMostrada)
        {
            fixadaMostrada = fixadaAgora?.Id;
            fixada.Content = fixadaAgora == null ? null : CartaoDaFixada(fixadaAgora);
        }

        var mensagens = Vm.ChatManager.Messages;
        if (mensagens.Count == 0)
        {
            quantasMostradas = 0;
            rolagem = null;
            lista.Content = Ui.Coluna(10,
                Ui.Icone("forum", 40, false, M3.OnSurfaceVariant).Centro(),
                Ui.Texto("Nenhuma mensagem ainda", Tipo.TitleMedium, M3.OnSurface).Centro(),
                Ui.Texto("As perguntas dos participantes aparecem aqui", Tipo.BodyMedium, M3.OnSurfaceVariant).Centro()).Centro();
            return;
        }
        var coluna = new StackPanel { Spacing = 16, Padding = new Thickness(24, 12, 24, 12) };
        foreach (var m in mensagens) coluna.Children.Add(Mensagem(m));
        var novas = mensagens.Count != quantasMostradas;
        var deslocamento = rolagem?.VerticalOffset ?? 0;
        rolagem = new ScrollViewer { Content = coluna, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        var r = rolagem;
        // Ao abrir e a cada mensagem nova, desce até a mais recente; senão fica onde estava.
        r.Loaded += (_, _) => r.ChangeView(null, novas ? r.ScrollableHeight : deslocamento, null, true);
        coluna.SizeChanged += (_, _) => { if (novas) r.ChangeView(null, r.ScrollableHeight, null, true); };
        lista.Content = r;
        quantasMostradas = mensagens.Count;
    }

    /// A fixada, como os participantes a veem: cartão tonal, até duas linhas, e o botão de desafixar.
    private FrameworkElement CartaoDaFixada(ChatMessage m)
    {
        var texto = Ui.Texto(m.Text, Tipo.BodyMedium, M3.OnSecondaryContainer);
        texto.MaxLines = 2;
        texto.VerticalAlignment = VerticalAlignment.Center;
        ToolTipService.SetToolTip(texto, m.Text);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(texto, "Fixada para os participantes: " + m.Text);
        var grade = Layout.Grade("auto,*,auto").Com(
            Ui.Icone("push_pin", 18, true, M3.OnSecondaryContainer).Centro(),
            texto.Coluna(1),
            new BotaoDeIcone("keep_off", Vm.UnpinMessage, VarianteDoIcone.Padrao, 32, ajuda: "Desafixar").Coluna(2));
        grade.ColumnSpacing = 10;
        return new Border
        {
            Background = M3.SecondaryContainer, CornerRadius = new CornerRadius(M3.Canto.Medio),
            Padding = new Thickness(12, 4, 4, 4), Margin = new Thickness(16, 4, 16, 4), Child = grade,
        };
    }

    private FrameworkElement Mensagem(ChatMessage m)
    {
        var estaFixada = Vm.ChatManager.PinnedMessage?.Id == m.Id;
        var cabecalho = Ui.Linha(8);
        if (m.IsProf) cabecalho.Children.Add(Ui.Texto("Você", Tipo.TitleSmall, M3.Primary).UmaLinha());
        else
        {
            // O nome abre o perfil da pessoa (sem efeito se ela não for conhecida).
            var nome = Ui.Texto(m.Sender, Tipo.TitleSmall, M3.OnSurface).UmaLinha();
            nome.Margin = new Thickness(6, 2, 6, 2);
            var link = new Clicavel(nome, M3.OnSurface, new CornerRadius(M3.Canto.Pequeno)) { AoClicar = () => Vm.AbrirPerfilPorNome(m.Sender), EscalaAoApertar = 1, Margin = new Thickness(-6, 0, -6, 0) };
            ToolTipService.SetToolTip(link, "Ver perfil");
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(link, m.Sender + ", ver perfil");
            cabecalho.Children.Add(link);
        }
        cabecalho.Children.Add(Ui.Texto(m.Timestamp.ToString("HH:mm"), Tipo.LabelMedium, M3.OnSurfaceVariant).UmaLinha().Centro());
        if (estaFixada) cabecalho.Children.Add(Ui.Icone("push_pin", 14, true, M3.OnSurfaceVariant).Centro().Ajuda("Fixada para os participantes"));
        var texto = Ui.Texto(m.Text, Tipo.BodyMedium, M3.OnSurface);
        texto.IsTextSelectionEnabled = true;
        var bloco = new Grid();
        bloco.Children.Add(Ui.Coluna(4, cabecalho, texto));
        if (m.IsProf)
        {
            // Só as do anfitrião podem ir para a tela de todos: o botão de fixar aparece sob o ponteiro.
            var fixar = new BotaoDeIcone(estaFixada ? "keep_off" : "keep", () =>
            {
                if (estaFixada) Vm.UnpinMessage(); else Vm.PinMessage(m);
            }, VarianteDoIcone.Padrao, 32, ajuda: estaFixada ? "Desafixar" : "Fixar para os participantes")
            {
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, -6, 0, 0), Opacity = 0,
            };
            bloco.Children.Add(fixar);
            bloco.Background = M3.Transparente;
            bloco.PointerEntered += (_, _) => fixar.Opacity = 1;
            bloco.PointerExited += (_, _) => fixar.Opacity = 0;
            fixar.GotFocus += (_, _) => fixar.Opacity = 1;
        }
        return bloco;
    }
}

/// Campos de texto sem o cromo do Fluent (o campo do Mac é `.plain` dentro da pílula).
public static class Campos
{
    public static TextBox Texto(string dica, Tipo tipo)
    {
        var t = new TextBox
        {
            PlaceholderText = dica,
            FontFamily = M3.FonteDeTexto(tipo.Peso()),
            FontSize = tipo.Tamanho(),
            Foreground = M3.OnSurface,
            BorderThickness = new Thickness(0),
            Background = M3.Transparente,
            VerticalAlignment = VerticalAlignment.Center,
            Padding = new Thickness(0),
            IsSpellCheckEnabled = true,
        };
        // O Fluent pinta o fundo e a borda ao passar o mouse e ao focar: o campo fica liso, como no Mac.
        foreach (var chave in new[] { "TextControlBackgroundPointerOver", "TextControlBackgroundFocused", "TextControlBorderBrushPointerOver", "TextControlBorderBrushFocused", "TextControlBackground", "TextControlBorderBrush" })
            t.Resources[chave] = M3.Transparente;
        t.Resources["TextControlForeground"] = M3.OnSurface;
        t.Resources["TextControlForegroundFocused"] = M3.OnSurface;
        t.Resources["TextControlForegroundPointerOver"] = M3.OnSurface;
        t.Resources["TextControlPlaceholderForeground"] = M3.OnSurfaceVariant;
        t.Resources["TextControlPlaceholderForegroundFocused"] = M3.OnSurfaceVariant;
        t.Resources["TextControlPlaceholderForegroundPointerOver"] = M3.OnSurfaceVariant;
        t.Resources["TextControlBorderThemeThicknessFocused"] = new Thickness(0);
        return t;
    }
}
