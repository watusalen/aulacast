using AulaCast.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Shapes;

namespace AulaCast.App.Interface;

/// Enquetes do anfitrião (`EnquetePanelView`, ADR-011): o início (botão e cartões das realizadas), o
/// formulário e o detalhe de uma (barras, quem votou). Desenha o próprio cabeçalho (título e voltar mudam).
public sealed class PainelEnquetes : IPainelLateral
{
    private enum Tela { Inicio, Criando, Detalhe }

    private readonly Contexto ctx;
    private MainViewModel Vm => ctx.Vm;
    private EnqueteManagerService Enquetes => ctx.Vm.Enquetes;
    private readonly Grid raiz = Layout.Grade("*", "auto,*");
    private readonly ContentControl cabecalho = new() { HorizontalContentAlignment = HorizontalAlignment.Stretch };
    private readonly ContentControl corpo = new() { HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch };
    private Tela tela = Tela.Inicio;
    private string? detalheId;
    private ErroDaEnquete? erro;
    /// Enquete cuja lista "quem votou" reabre quando o perfil aberto a partir dela fechar.
    private string? voltarParaALista;
    private ContentDialog? dialogo;
    private string? formularioDe;   // assinatura do que o formulário mostra (refeito só quando muda)

    public FrameworkElement Raiz => raiz;
    public Action VoltarAFerramentas { get; set; } = () => { };
    public Action Fechar { get; set; } = () => { };

    public PainelEnquetes(Contexto ctx, string? abrirDetalhe = null, bool criando = false)
    {
        this.ctx = ctx;
        raiz.Children.Add(cabecalho);
        raiz.Children.Add(corpo.NaLinha(1));
        if (abrirDetalhe != null) { tela = Tela.Detalhe; detalheId = abrirDetalhe; }
        else if (criando) tela = Tela.Criando;
        Atualizar();
    }

    private string Titulo => tela switch { Tela.Inicio => "Enquetes", Tela.Criando => "Nova enquete", _ => "Enquete" };

    private void Ir(Tela nova, string? id = null)
    {
        erro = null;
        tela = nova;
        detalheId = id;
        formularioDe = null;
        Atualizar();
    }

    public void Atualizar()
    {
        cabecalho.Content = PainelPrincipal.Cabecalho(Titulo, tela == Tela.Inicio ? VoltarAFerramentas : () => Ir(Tela.Inicio), Fechar);
        // Ao fechar o perfil aberto pela lista "quem votou", a lista volta.
        if (voltarParaALista != null && Vm.AlunoAberto == null)
        {
            var id = voltarParaALista;
            voltarParaALista = null;
            MostrarQuemVotou(id);
        }
        if (tela == Tela.Criando)
        {
            // O formulário não é refeito a cada mudança do view model: os campos perderiam o foco.
            var assinatura = $"{Enquetes.TemEnqueteAberta}|{Vm.RecadoDaEnquete}|{erro}|{Vm.RascunhoDaEnquete.Campos.Count}";
            if (assinatura == formularioDe) return;
            formularioDe = assinatura;
        }
        if (tela == Tela.Inicio && Enquetes.Realizadas.Count == 0)
        {
            // Sem enquetes: o botão e o aviso no centro do painel, como em Participantes e Arquivos.
            var g = Layout.Grade("*", "auto,*");
            g.RowSpacing = 12;
            g.Padding = new Thickness(16, 0, 16, 16);
            if (Vm.RecadoDaEnquete is { } recado) g.Children.Add(Dica(recado));
            g.Children.Add(EstadoVazio().NaLinha(1));
            corpo.Content = g;
            return;
        }
        var col = new StackPanel { Spacing = 12, Padding = new Thickness(16, 0, 16, 16) };
        if (Vm.RecadoDaEnquete is { } r) col.Children.Add(Dica(r));
        switch (tela)
        {
            case Tela.Inicio: Inicio(col); break;
            case Tela.Criando: Criar(col); break;
            default: Detalhe(col); break;
        }
        var rolagem = corpo.Content as ScrollViewer;
        var deslocamento = rolagem?.VerticalOffset ?? 0;
        var nova = new ScrollViewer { Content = col };
        corpo.Content = nova;
        if (deslocamento > 0) nova.Loaded += (_, _) => nova.ChangeView(null, deslocamento, null, true);
    }

    // MARK: Início

    private void Inicio(StackPanel col)
    {
        col.Children.Add(BotaoCriar());
        col.Children.Add(Rotulo($"Realizadas · {Enquetes.Realizadas.Count}"));
        foreach (var e in Enquetes.Realizadas) col.Children.Add(CartaoDaRealizada(e));
    }

    private FrameworkElement BotaoCriar()
    {
        var c = Ui.Coluna(12, new Botao("Criar enquete", () => Ir(Tela.Criando), "add", ativo: Vm.IsRoomOpen).Centro());
        if (!Vm.IsRoomOpen) c.Children.Add(BannerDeErro("A sala está fechada. Não dá para abrir enquete até ela reabrir"));
        return c;
    }

    private FrameworkElement EstadoVazio()
    {
        var titulo = Ui.Texto("Nenhuma enquete realizada", Tipo.TitleMedium, M3.OnSurface);
        var dica = Ui.Texto("As que você fizer nesta sessão aparecem aqui, com os resultados", Tipo.BodyMedium, M3.OnSurfaceVariant);
        dica.TextAlignment = TextAlignment.Center;
        dica.TextWrapping = TextWrapping.Wrap;
        var botao = BotaoCriar();
        botao.Margin = new Thickness(0, 8, 0, 0);
        var col = Ui.Coluna(10, Ui.Icone("bar_chart", 40, false, M3.OnSurfaceVariant).Centro(), titulo.Centro(), dica.Centro(), botao);
        col.VerticalAlignment = VerticalAlignment.Center;
        return col;
    }

    private FrameworkElement CartaoDaRealizada(Enquete e)
    {
        var topo = Layout.Grade("*,auto").Com(
            Etiqueta(e.Aberta ? "Aberta agora" : "Encerrada", e.Aberta ? M3.PrimaryContainer : M3.SurfaceContainerHigh, e.Aberta ? M3.OnPrimaryContainer : M3.OnSurface).Esquerda(),
            Ui.Texto($"{e.AbertaEm:HH:mm}", Tipo.LabelMedium, M3.OnSurfaceVariant).Coluna(1));
        var pergunta = Ui.Texto(e.Pergunta, Tipo.TitleSmall, M3.OnSurface);
        pergunta.TextWrapping = TextWrapping.Wrap;
        var col = Ui.Coluna(8, topo, pergunta, Ui.Texto(Resumo(e), Tipo.BodySmall, M3.OnSurfaceVariant));
        col.Padding = new Thickness(12);
        var botao = new Clicavel(col, M3.OnSurface, new CornerRadius(M3.Canto.Grande))
        {
            Background = e.Aberta ? M3.SurfaceContainerHigh : M3.SurfaceContainer,
            EscalaAoApertar = 0.99,
            AoClicar = () => Ir(Tela.Detalhe, e.Id),
        };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(botao, $"{(e.Aberta ? "Aberta agora" : "Encerrada")}, {e.Pergunta}, {Resumo(e)}");
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetHelpText(botao, "Abre o resultado");
        return botao;
    }

    /// "Listas na frente · 5 de 6 votaram", ou o empate, ou "Nenhum voto".
    private string Resumo(Enquete e)
    {
        var votaram = $"{e.Votantes} de {Turma(e).Total} votaram";
        var totais = e.Totais;
        var maior = totais.Count == 0 ? 0 : totais.Values.Max();
        if (maior <= 0) return $"Nenhum voto · {votaram}";
        var lideres = e.Opcoes.Where(o => totais.GetValueOrDefault(o.Id) == maior).ToList();
        var quem = lideres.Count == 1 ? $"{lideres[0].Texto}{(e.Aberta ? " na frente" : "")}" : $"Empate entre {string.Join(", ", lideres.Select(o => o.Texto))}";
        return $"{quem} · {votaram}";
    }

    /// Quem votou e quem não, por pessoa e pela presença registrada (não pelo que está conectado agora).
    private TurmaDaEnquete Turma(Enquete e) => e.Turma(Vm.Ledger.Todos());

    // MARK: Detalhe

    private void Detalhe(StackPanel col)
    {
        var e = Enquetes.Realizadas.FirstOrDefault(x => x.Id == detalheId);
        if (e == null) { col.Children.Add(Ui.Texto("Esta enquete não está mais na lista", Tipo.BodyMedium, M3.OnSurfaceVariant)); return; }
        col.Children.Add(CartaoDaPergunta(e, e.Aberta ? null : "Encerrada"));
        col.Children.Add(Barras(e));
        col.Children.Add(LinhaDeVotaram(e));
        if (!e.Aberta) return;
        col.Children.Add(Ui.Divisor().Margem(0, 4, 0, 4));
        col.Children.Add(new Botao("Encerrar enquete", () => ConfirmarEncerrar(e.Id), variante: VarianteDoBotao.Perigo).Esquerda());
    }

    private async void ConfirmarEncerrar(string id)
    {
        var d = Dialogo("Encerrar a enquete?", Ui.Texto("Os participantes deixam de votar e veem o resultado final", Tipo.BodyMedium, M3.OnSurfaceVariant));
        d.PrimaryButtonText = "Encerrar";
        d.CloseButtonText = "Cancelar";
        d.DefaultButton = ContentDialogButton.Close;
        if (await d.ShowAsync() == ContentDialogResult.Primary) Vm.EncerrarEnquete(id);
    }

    /// Diálogo do sistema com as cores e os cantos do M3 (o `.alert` e a `.sheet` do Mac são nativos).
    private ContentDialog Dialogo(string titulo, UIElement conteudo)
    {
        var d = new ContentDialog
        {
            XamlRoot = raiz.XamlRoot,
            Title = Ui.Texto(titulo, Tipo.HeadlineSmall, M3.OnSurface),
            Content = conteudo,
            Background = M3.SurfaceContainerHigh,
            CornerRadius = new CornerRadius(M3.Canto.ExtraGrande),
            RequestedTheme = M3.Escuro ? ElementTheme.Dark : ElementTheme.Light,
        };
        d.Resources["ContentDialogBorderThemeBrush"] = M3.Transparente;
        return d;
    }

    private FrameworkElement LinhaDeVotaram(Enquete e)
    {
        var texto = Ui.Texto($"{e.Votantes} de {Turma(e).Total} votaram", Tipo.LabelLarge, M3.OnSurfaceVariant);
        // Na anônima não há lista: saber quem faltou revelaria quem votou.
        if (e.Anonima) return texto;
        var linha = Layout.Grade("*,auto").Com(texto.Centro().Esquerda(), Ui.Texto("Ver quem votou", Tipo.LabelLarge, M3.Primary).Centro().Coluna(1));
        linha.MinHeight = 40;
        var b = new Clicavel(linha, M3.Primary, new CornerRadius(M3.Canto.Pequeno)) { EscalaAoApertar = 1, AoClicar = () => MostrarQuemVotou(e.Id) };
        b.Ajuda("Ver quem votou e quem não votou");
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetHelpText(b, "Mostra quem votou e quem não votou");
        return b;
    }

    // MARK: Quem votou

    private async void MostrarQuemVotou(string id)
    {
        if (dialogo != null || raiz.XamlRoot == null) return;
        var e = Enquetes.Realizadas.FirstOrDefault(x => x.Id == id);
        if (e == null) return;
        var lista = new StackPanel();
        foreach (var item in LinhasDoPopup(e)) lista.Children.Add(LinhaDoPopup(item, id));
        var conteudo = Ui.Coluna(8, Ui.Texto($"{e.Votantes} de {Turma(e).Total} votaram", Tipo.BodyMedium, M3.OnSurfaceVariant),
            new ScrollViewer { Content = lista, Height = 360 });
        conteudo.Width = 340;
        dialogo = Dialogo("Quem votou", conteudo);
        dialogo.CloseButtonText = "Fechar";
        try { await dialogo.ShowAsync(); } finally { dialogo = null; }
    }

    /// Quem não votou primeiro (é quem o anfitrião quer achar), depois quem votou, por nome.
    private List<(string Id, string Nome, bool Votou, string Escolha)> LinhasDoPopup(Enquete e)
    {
        var faltaram = Turma(e).NaoVotaram.Select(r => (r.PessoaId, r.Nome ?? "", false, ""));
        var votaram = e.Votos.Keys
            .Select(p => (p, Vm.Ledger.ResumoDaPessoa(p)?.Nome ?? e.Nomes.GetValueOrDefault(p) ?? "", true, e.Escolha(p)))
            .OrderBy(x => x.Item2, StringComparer.Create(System.Globalization.CultureInfo.GetCultureInfo("pt-BR"), true));
        return faltaram.Concat(votaram).ToList();
    }

    /// Tocar fecha a lista e abre o perfil (o mesmo da lista de participantes).
    private FrameworkElement LinhaDoPopup((string Id, string Nome, bool Votou, string Escolha) item, string enqueteId)
    {
        var textos = Ui.Coluna(0, Ui.Texto(item.Nome, Tipo.BodyMedium, M3.OnSurface).UmaLinha());
        if (item.Escolha.Length > 0)
        {
            var esc = Ui.Texto(item.Escolha, Tipo.BodySmall, M3.OnSurfaceVariant);
            esc.TextWrapping = TextWrapping.Wrap;
            esc.MaxLines = 2;
            textos.Children.Add(esc);
        }
        textos.VerticalAlignment = VerticalAlignment.Center;
        var g = Layout.Grade("auto,*,auto").Com(Avatar.DeIniciais(item.Nome), textos.Coluna(1),
            Ui.Texto(item.Votou ? "Votou" : "Não votou", Tipo.LabelLarge, item.Votou ? M3.OnSurfaceVariant : M3.OnSurface).Centro().Coluna(2));
        g.ColumnSpacing = 10;
        g.Padding = new Thickness(0, 8, 0, 8);
        return new Clicavel(g, M3.OnSurface, new CornerRadius(M3.Canto.Pequeno))
        {
            EscalaAoApertar = 1,
            AoClicar = () =>
            {
                voltarParaALista = enqueteId;
                dialogo?.Hide();
                Vm.AlunoAberto = item.Id;
            },
        };
    }

    // MARK: Peças

    private FrameworkElement CartaoDaPergunta(Enquete e, string? legenda)
    {
        var col = Ui.Coluna(8);
        if (legenda != null) col.Children.Add(Ui.Texto(legenda, Tipo.LabelMedium, M3.OnSurfaceVariant));
        var p = Ui.Texto(e.Pergunta, Tipo.TitleSmall, M3.OnSurface);
        p.TextWrapping = TextWrapping.Wrap;
        col.Children.Add(p);
        col.Children.Add(Ui.Linha(8,
            Etiqueta(e.Tipo, M3.SurfaceContainerHigh, M3.OnSurface),
            Etiqueta(e.Anonima ? "Votos anônimos" : "Nominal", e.Anonima ? M3.PrimaryContainer : M3.TertiaryContainer,
                e.Anonima ? M3.OnPrimaryContainer : M3.OnTertiaryContainer)));
        return Ui.Superficie(col, M3.SurfaceContainer, M3.Canto.Grande, new Thickness(12));
    }

    private static Border Etiqueta(string texto, Microsoft.UI.Xaml.Media.Brush fundo, Microsoft.UI.Xaml.Media.Brush cor) => new()
    {
        Background = fundo,
        CornerRadius = new CornerRadius(10),
        Height = 20,
        Padding = new Thickness(8, 0, 8, 0),
        Child = Ui.Texto(texto, Tipo.LabelMedium, cor).Centro(),
    };

    private static FrameworkElement Barras(Enquete e)
    {
        var totais = e.Totais;
        var col = Ui.Coluna(12);
        foreach (var o in e.Opcoes)
        {
            var n = totais.GetValueOrDefault(o.Id);
            var p = e.Percentual(n);
            var nome = Ui.Texto(o.Texto, Tipo.BodyMedium, M3.OnSurface);
            nome.TextWrapping = TextWrapping.Wrap;
            var topo = Layout.Grade("*,auto").Com(nome, Ui.Texto($"{n} ({p}%)", Tipo.LabelLarge, M3.OnSurface).Coluna(1));
            topo.ColumnSpacing = 8;
            var barra = new Grid { Height = 8, CornerRadius = new CornerRadius(4), Background = M3.SecondaryContainer };
            barra.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(p, 0), GridUnitType.Star) });
            barra.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(100 - p, 0), GridUnitType.Star) });
            if (p > 0) barra.Children.Add(new Rectangle { Fill = M3.Primary, RadiusX = 4, RadiusY = 4 });
            var item = Ui.Coluna(4, topo, barra);
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(item, $"{o.Texto}, {n} {(n == 1 ? "voto" : "votos")}, {p} por cento");
            col.Children.Add(item);
        }
        return col;
    }

    private static FrameworkElement Dica(string texto)
    {
        var t = Ui.Texto(texto, Tipo.BodySmall, M3.OnSurfaceVariant);
        t.TextWrapping = TextWrapping.Wrap;
        t.Margin = new Thickness(12, 8, 12, 8);
        var g = Layout.Grade("4,*").Com(new Rectangle { Fill = M3.Primary }, t.Coluna(1));
        g.Background = M3.SurfaceContainer;
        g.CornerRadius = new CornerRadius(M3.Canto.Medio);
        return g;
    }

    private static FrameworkElement BannerDeErro(string mensagem)
    {
        var t = Ui.Texto(mensagem, Tipo.BodyMedium, M3.OnErrorContainer);
        t.TextWrapping = TextWrapping.Wrap;
        t.VerticalAlignment = VerticalAlignment.Center;
        var g = Layout.Grade("auto,*").Com(Ui.Icone("error", 20, true, M3.OnErrorContainer).Centro(), t.Coluna(1));
        g.ColumnSpacing = 12;
        return Ui.Superficie(g, M3.ErrorContainer, M3.Canto.Medio, new Thickness(12, 8, 12, 8));
    }

    private static FrameworkElement Rotulo(string texto) => Ui.Texto(texto, Tipo.LabelMedium, M3.OnSurfaceVariant).Margem(0, 4, 0, 0);

    // MARK: Formulário

    private bool ErroNaPergunta => erro is ErroDaEnquete.SemPergunta or ErroDaEnquete.PerguntaLonga;

    /// Campos com problema: os vazios (poucas opções) ou os repetidos.
    private bool OpcaoComErro(RascunhoDaEnquete.Campo c)
    {
        var texto = c.Texto.Trim();
        return erro switch
        {
            ErroDaEnquete.PoucasOpcoes => texto.Length == 0,
            ErroDaEnquete.OpcoesRepetidas => Vm.RascunhoDaEnquete.Campos.Count(o => string.Equals(o.Texto.Trim(), texto, StringComparison.CurrentCultureIgnoreCase)) > 1,
            ErroDaEnquete.OpcaoLonga or ErroDaEnquete.MuitasOpcoes => true,
            _ => false,
        };
    }

    private readonly Dictionary<string, CampoContornado> campos = new();

    private void Criar(StackPanel col)
    {
        if (Enquetes.TemEnqueteAberta) col.Children.Add(Dica("As enquetes abertas continuam abertas"));
        var r = Vm.RascunhoDaEnquete;
        campos.Clear();
        var form = Ui.Coluna(8);
        form.Children.Add(Rotulo("Pergunta"));
        var pergunta = new CampoContornado("Ex.: Qual linguagem vamos ver primeiro?", "Pergunta", r.Pergunta, EnqueteManagerService.MaxPergunta, multilinha: true, ErroNaPergunta);
        campos["pergunta"] = pergunta;
        var contador = Ui.Texto("", Tipo.LabelSmall, M3.OnSurfaceVariant);
        void Contar()
        {
            var n = Texto.Comprimento(r.Pergunta);
            var noLimite = n >= EnqueteManagerService.MaxPergunta;
            contador.Text = noLimite ? $"Limite de {EnqueteManagerService.MaxPergunta} caracteres" : $"{n}/{EnqueteManagerService.MaxPergunta}";
            contador.Foreground = noLimite ? M3.Error : M3.OnSurfaceVariant;
        }
        pergunta.Mudou = t => { r.Pergunta = t; Contar(); LimparErro(); };
        Contar();
        form.Children.Add(pergunta);
        var apoio = Layout.Grade("*,auto").Com(contador.Coluna(1));
        if (ErroNaPergunta && erro is { } e1) apoio.Children.Add(ApoioDeErro(e1.Mensagem()));
        form.Children.Add(apoio);

        form.Children.Add(Rotulo($"Opções ({EnqueteManagerService.MinOpcoes} a {EnqueteManagerService.MaxOpcoes})"));
        for (var i = 0; i < r.Campos.Count; i++)
        {
            var c = r.Campos[i];
            var numero = i + 1;
            var campo = new CampoContornado($"Opção {numero}", $"Opção {numero}", c.Texto, EnqueteManagerService.MaxOpcao, false, OpcaoComErro(c));
            campos[c.Id.ToString()] = campo;
            // O contador só aparece perto do limite: a opção é curta e o texto não é cortado em silêncio.
            var limite = Ui.Texto("", Tipo.LabelSmall, M3.OnSurfaceVariant);
            limite.HorizontalAlignment = HorizontalAlignment.Right;
            void ContarOpcao()
            {
                var n = Texto.Comprimento(c.Texto);
                limite.Visibility = n >= EnqueteManagerService.MaxOpcao * 3 / 4 ? Visibility.Visible : Visibility.Collapsed;
                limite.Text = n >= EnqueteManagerService.MaxOpcao ? $"Limite de {EnqueteManagerService.MaxOpcao} caracteres" : $"{n}/{EnqueteManagerService.MaxOpcao}";
                limite.Foreground = n >= EnqueteManagerService.MaxOpcao ? M3.Error : M3.OnSurfaceVariant;
            }
            campo.Mudou = t => { c.Texto = t; ContarOpcao(); LimparErro(); };
            ContarOpcao();
            var linha = Layout.Grade("*,auto").Com(campo);
            linha.ColumnSpacing = 4;
            if (r.Campos.Count > EnqueteManagerService.MinOpcoes)
                linha.Children.Add(new BotaoDeIcone("close", () => { r.Campos.Remove(c); Atualizar(); }, VarianteDoIcone.Padrao, 40, ajuda: $"Remover opção {numero}").Centro().Coluna(1));
            form.Children.Add(Ui.Coluna(4, linha, limite));
        }
        if (erro is { } e2 && !ErroNaPergunta) form.Children.Add(ApoioDeErro(e2.Mensagem()));
        if (r.Campos.Count < EnqueteManagerService.MaxOpcoes)
            form.Children.Add(new Botao("Adicionar opção", () => { r.Campos.Add(new RascunhoDaEnquete.Campo()); Atualizar(); }, "add", VarianteDoBotao.Texto, 48).Esquerda());
        form.Children.Add(new LinhaDeAlternancia("Múltipla escolha", r.Multipla, v => r.Multipla = v) { Margin = new Thickness(-8, 0, -8, 0) });
        form.Children.Add(new LinhaDeAlternancia("Votos anônimos", r.Anonima, v => r.Anonima = v) { Margin = new Thickness(-8, 0, -8, 0) });
        var abrir = new Botao("Abrir enquete", Abrir).Esquerda();
        abrir.Margin = new Thickness(0, 4, 0, 0);
        form.Children.Add(abrir);
        col.Children.Add(form);
    }

    /// Qualquer edição apaga o erro antigo: ele só vale para o que foi enviado.
    private void LimparErro()
    {
        if (erro == null) return;
        erro = null;
        formularioDe = null;
        var foco = campos.FirstOrDefault(c => c.Value.TemFoco).Key;
        Atualizar();
        if (foco != null && campos.TryGetValue(foco, out var c2)) c2.Focar(noFim: true);
    }

    private static FrameworkElement ApoioDeErro(string mensagem)
    {
        var t = Ui.Texto(mensagem, Tipo.LabelSmall, M3.Error);
        t.TextWrapping = TextWrapping.Wrap;
        var l = Layout.Grade("auto,*").Com(Ui.Icone("error", 14, true, M3.Error), t.Coluna(1));
        l.ColumnSpacing = 4;
        return l;
    }

    private void Abrir()
    {
        var r = Vm.RascunhoDaEnquete;
        if (Vm.AbrirEnquete(r.Pergunta, r.Campos.Select(c => c.Texto), r.Multipla, r.Anonima) is { } falha)
        {
            erro = falha;
            formularioDe = null;
            Atualizar();
            // O foco vai para o campo com problema, onde a mensagem aparece.
            var chave = falha is ErroDaEnquete.SemPergunta or ErroDaEnquete.PerguntaLonga ? "pergunta" : r.Campos.FirstOrDefault(OpcaoComErro)?.Id.ToString();
            if (chave != null && campos.TryGetValue(chave, out var c)) c.Focar();
            return;
        }
        erro = null;
        Vm.RascunhoDaEnquete = new RascunhoDaEnquete();
        if (Enquetes.Atual is { } nova) Ir(Tela.Detalhe, nova.Id);
    }
}

/// Campo de texto contornado do M3: 48 de altura, contorno de 1 e, com foco ou erro, de 2 (primário
/// ou de erro). Corta no limite de caracteres (por grafema, como o `String.count` do Mac).
public sealed class CampoContornado : Grid
{
    private readonly TextBox caixa;
    private readonly Border contorno = new() { CornerRadius = new CornerRadius(M3.Canto.Pequeno), IsHitTestVisible = false };
    private readonly bool comErro;
    private readonly int limite;
    public Action<string> Mudou { get; set; } = _ => { };
    public bool TemFoco { get; private set; }

    public CampoContornado(string dica, string rotulo, string texto, int limite, bool multilinha, bool comErro)
    {
        this.comErro = comErro;
        this.limite = limite;
        MinHeight = 48;
        caixa = Campos.Texto(dica, Tipo.BodyMedium);
        caixa.Text = texto;
        caixa.Margin = new Thickness(12);
        caixa.TextWrapping = multilinha ? TextWrapping.Wrap : TextWrapping.NoWrap;
        caixa.AcceptsReturn = false;
        if (multilinha) caixa.MaxHeight = 4 * 20;
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(caixa, rotulo);
        caixa.TextChanged += (_, _) =>
        {
            if (Texto.Comprimento(caixa.Text) > this.limite)
            {
                caixa.Text = Texto.Prefixo(caixa.Text, this.limite);
                caixa.SelectionStart = caixa.Text.Length;
                return;
            }
            Mudou(caixa.Text);
        };
        caixa.GotFocus += (_, _) => { TemFoco = true; Pintar(); };
        caixa.LostFocus += (_, _) => { TemFoco = false; Pintar(); };
        Children.Add(caixa);
        Children.Add(contorno);
        Pintar();
    }

    private void Pintar()
    {
        contorno.BorderBrush = comErro ? M3.Error : TemFoco ? M3.Primary : M3.Outline;
        contorno.BorderThickness = new Thickness(TemFoco || comErro ? 2 : 1);
    }

    public void Focar(bool noFim = false)
    {
        caixa.Focus(FocusState.Programmatic);
        if (noFim) caixa.SelectionStart = caixa.Text.Length;
    }
}
