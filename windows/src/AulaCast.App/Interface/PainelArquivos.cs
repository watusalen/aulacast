using AulaCast.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;

namespace AulaCast.App.Interface;

/// Arquivos (`SharedFilesPanelView`): "Meus arquivos", o que o anfitrião disponibiliza para baixar, e
/// "Dos participantes", o que eles enviaram (`RecebidosPanelView`, ADR-013).
public sealed class PainelArquivos : IPainelLateral
{
    private readonly Contexto ctx;
    private MainViewModel Vm => ctx.Vm;
    private readonly Grid raiz = Layout.Grade("*", "auto,*");
    private readonly StackPanel abas = new() { Orientation = Orientation.Horizontal, Spacing = 6, Padding = new Thickness(16, 8, 16, 12) };
    private readonly ContentControl corpo = new() { HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch };
    private bool recebidos;
    private bool arrastandoPorCima;
    /// Arquivos recém-compartilhados, destacados por alguns segundos.
    private readonly HashSet<string> recentes = new();
    private HashSet<string> idsConhecidos;

    public FrameworkElement Raiz => raiz;

    public PainelArquivos(Contexto ctx, bool comecarNosRecebidos = false)
    {
        this.ctx = ctx;
        recebidos = comecarNosRecebidos;
        idsConhecidos = Vm.SharedFiles.Select(f => f.Id).ToHashSet();
        raiz.Children.Add(abas);
        raiz.Children.Add(corpo.NaLinha(1));
        // Soltar arquivos em qualquer lugar do painel os compartilha (na aba "Meus arquivos").
        raiz.AllowDrop = true;
        raiz.Background = M3.Transparente;
        raiz.DragOver += (_, e) =>
        {
            if (recebidos || !e.DataView.Contains(StandardDataFormats.StorageItems)) return;
            e.AcceptedOperation = DataPackageOperation.Copy;
            e.DragUIOverride.Caption = "Compartilhar";
            if (!arrastandoPorCima) { arrastandoPorCima = true; Atualizar(); }
        };
        raiz.DragLeave += (_, _) => { if (arrastandoPorCima) { arrastandoPorCima = false; Atualizar(); } };
        raiz.Drop += async (_, e) =>
        {
            arrastandoPorCima = false;
            Atualizar();
            if (recebidos || !e.DataView.Contains(StandardDataFormats.StorageItems)) return;
            var itens = await e.DataView.GetStorageItemsAsync();
            // Todos de uma vez: o aviso de pastas puladas vale para o lote inteiro.
            var caminhos = itens.Select(i => i.Path).Where(p => !string.IsNullOrEmpty(p)).ToList();
            if (caminhos.Count > 0) Vm.ShareFiles(caminhos);
        };
        Atualizar();
    }

    public void Atualizar()
    {
        NotarNovos();
        abas.Children.Clear();
        abas.Children.Add(Aba("Meus arquivos", !recebidos, null, () => { recebidos = false; Atualizar(); }));
        abas.Children.Add(Aba("Dos participantes", recebidos, Vm.ArquivosRecebidos.Count + Vm.EnviosEmAndamento.Count, () => { recebidos = true; Atualizar(); }));
        corpo.Content = recebidos ? Recebidos() : Compartilhados();
    }

    private void NotarNovos()
    {
        var ids = Vm.SharedFiles.Select(f => f.Id).ToHashSet();
        var novos = ids.Except(idsConhecidos).ToList();
        idsConhecidos = ids;
        if (novos.Count == 0 || ctx.Estatico) return;
        recentes.UnionWith(novos);
        DispatcherQueueTimerSeguro? t = null;
        t = new DispatcherQueueTimerSeguro(ctx, TimeSpan.FromSeconds(2.5), () => { t?.Parar(); recentes.ExceptWith(novos); Atualizar(); });
    }

    /// Pílula de aba: selecionada em azul tonal (com contador), as outras só com contorno.
    public static FrameworkElement Aba(string titulo, bool ativa, int? contador, Action escolher)
    {
        var frente = ativa ? M3.OnSecondaryContainer : M3.OnSurface;
        var linha = Ui.Linha(8, new TextBlock { Text = titulo, FontFamily = M3.FonteDeTexto(ativa ? 500 : 400), FontSize = 14, Foreground = frente, VerticalAlignment = VerticalAlignment.Center });
        if (contador is > 0 and { } n) linha.Children.Add(Ui.Pilula(n.ToString(), M3.OnSecondaryContainer, M3.SecondaryContainer));
        linha.VerticalAlignment = VerticalAlignment.Center;
        linha.Padding = new Thickness(14, 0, 14, 0);
        var botao = new Clicavel(linha, frente, new CornerRadius(18))
        {
            Height = 36,
            Background = ativa ? M3.SecondaryContainer : M3.Transparente,
            BorderBrush = M3.Outline,
            BorderThickness = new Thickness(ativa ? 0 : 1.5),
            AoClicar = escolher,
        };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(botao, titulo);
        if (ativa) Microsoft.UI.Xaml.Automation.AutomationProperties.SetItemStatus(botao, "Selecionada");
        return botao;
    }

    // MARK: Meus arquivos

    private FrameworkElement Compartilhados()
    {
        var vazio = Vm.SharedFiles.Count == 0;
        var grade = Layout.Grade("*", vazio ? "*,auto" : "auto,auto,*");
        grade.RowSpacing = 12;
        grade.Padding = new Thickness(0, 4, 0, 0);
        // Sem arquivos, a área de soltar ocupa o painel; com arquivos, vira um cartão compacto no topo.
        var area = AreaDeSoltar(vazio);
        area.Margin = new Thickness(16, 0, 16, vazio ? 16 : 0);
        grade.Children.Add(area);
        if (Vm.SharedFilesNotice is { } aviso)
        {
            var t = Ui.Texto(aviso, Tipo.BodySmall, M3.OnErrorContainer);
            t.TextWrapping = TextWrapping.Wrap;
            t.VerticalAlignment = VerticalAlignment.Center;
            var l = Layout.Grade("auto,*").Com(Ui.Icone("warning", 18, true, M3.OnErrorContainer).Centro(), t.Coluna(1));
            l.ColumnSpacing = 8;
            grade.Children.Add(Ui.Superficie(l, M3.ErrorContainer, M3.Canto.Medio, new Thickness(12)).Margem(16, 0, 16, 0).NaLinha(1));
        }
        if (!vazio)
        {
            var lista = new StackPanel { Spacing = 4, Padding = new Thickness(8, 0, 8, 12) };
            foreach (var a in Vm.SharedFiles) lista.Children.Add(Linha(a));
            grade.Children.Add(new ScrollViewer { Content = lista }.NaLinha(2));
        }
        return grade;
    }

    /// Cartão de borda tracejada com "Escolher arquivos"; com algo arrastado por cima, vira
    /// primaryContainer com borda sólida.
    private FrameworkElement AreaDeSoltar(bool preenche)
    {
        var sobre = arrastandoPorCima;
        var titulo = Ui.Texto(sobre ? "Solte para compartilhar" : "Arraste arquivos até aqui", Tipo.TitleMedium, sobre ? M3.OnPrimaryContainer : M3.OnSurface);
        titulo.TextAlignment = TextAlignment.Center;
        var escolher = new Botao("Escolher arquivos", Escolher, variante: VarianteDoBotao.Tonal, altura: 40).Ajuda("Escolher arquivos para os participantes baixarem");
        escolher.Margin = new Thickness(0, 4, 0, 0);
        var col = Ui.Coluna(12, Ui.Icone(sobre ? "download" : "upload", 40, sobre, sobre ? M3.Primary : M3.OnSurfaceVariant).Centro(), titulo.Centro(), escolher.Centro());
        col.VerticalAlignment = VerticalAlignment.Center;
        col.Padding = new Thickness(16, 20, 16, 20);
        var area = new Grid();
        var borda = new Rectangle
        {
            RadiusX = M3.Canto.ExtraGrande, RadiusY = M3.Canto.ExtraGrande,
            Fill = sobre ? M3.PrimaryContainer : M3.Transparente,
            Stroke = sobre ? M3.Primary : M3.Outline,
            StrokeThickness = sobre ? 2 : 1.5,
        };
        if (!sobre) borda.StrokeDashArray = new DoubleCollection { 4, 2.67 };
        area.Children.Add(borda);
        area.Children.Add(col);
        if (preenche) area.VerticalAlignment = VerticalAlignment.Stretch;
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(area, "Área para soltar arquivos");
        return area;
    }

    private async void Escolher()
    {
        var caminhos = await ctx.EscolherArquivos();
        if (caminhos.Count > 0) Vm.ShareFiles(caminhos);
    }

    public static FrameworkElement Miniatura()
    {
        var g = new Grid { Width = 40, Height = 40, Background = M3.SecondaryContainer, CornerRadius = new CornerRadius(M3.Canto.Medio) };
        g.Children.Add(Ui.Icone("description", 22, false, M3.OnSecondaryContainer).Centro());
        return g;
    }

    /// Item de lista: ícone, nome, tamanho e a situação, uma informação por linha (o painel tem 360).
    private FrameworkElement Linha(SharedFile a)
    {
        var nome = Ui.Texto(a.Name, Tipo.BodyLarge, M3.OnSurface).UmaLinha();
        nome.TextTrimming = TextTrimming.CharacterEllipsis;
        nome.Ajuda(a.Name);
        var situacao = Ui.Texto(Situacao(Vm.FileDownloadStatsPorArquivo.GetValueOrDefault(a.Id)), Tipo.LabelMedium, M3.OnSurfaceVariant).UmaLinha();
        situacao.Margin = new Thickness(0, 2, 0, 0);
        var textos = Ui.Coluna(2, nome, Ui.Texto(TamanhoDeArquivo.Formatar(a.Size), Tipo.BodyMedium, M3.OnSurfaceVariant), situacao);
        var fechar = new BotaoDeIcone("close", () => Vm.RemoveSharedFile(a.Id), VarianteDoIcone.Padrao, 36, ajuda: "Parar de compartilhar");
        fechar.VerticalAlignment = VerticalAlignment.Top;
        var g = Layout.Grade("auto,*,auto").Com(Miniatura().Topo(), textos.Coluna(1), fechar.Coluna(2));
        g.ColumnSpacing = 14;
        g.Padding = new Thickness(12, 10, 12, 10);
        g.CornerRadius = new CornerRadius(M3.Canto.Grande);
        g.Background = recentes.Contains(a.Id) ? M3.TertiaryContainer : M3.Transparente;
        return g;
    }

    /// Ninguém baixou ainda: para quantos está disponível; já baixaram: "3 de 4 baixaram". O total é o
    /// histórico da transmissão (quem baixa e sai não encolhe o "de Y").
    private string Situacao(FileDownloadStats? estatisticas)
    {
        var pessoas = Vm.ClientManager.TotalIdentificadosNaAula;
        var concluidos = estatisticas?.Concluidos ?? 0;
        if (concluidos > 0)
        {
            var total = Math.Max(pessoas, concluidos);
            return pessoas > 0 ? $"{concluidos} de {total} baixaram" : concluidos == 1 ? "1 baixou" : $"{concluidos} baixaram";
        }
        return pessoas switch
        {
            0 => "Disponível para os participantes",
            1 => "Disponível para 1 participante",
            _ => $"Disponível para {pessoas} participantes",
        };
    }

    // MARK: Dos participantes

    private FrameworkElement Recebidos()
    {
        var grade = Layout.Grade("*", "auto,*,auto");
        if (Vm.RecadoDosRecebidos is { } recado)
        {
            var t = Ui.Texto(recado, Tipo.BodySmall, M3.OnErrorContainer);
            t.TextWrapping = TextWrapping.Wrap;
            grade.Children.Add(Ui.Superficie(t, M3.ErrorContainer, M3.Canto.Medio, new Thickness(12)).Margem(16, 0, 16, 8));
        }
        if (Vm.ArquivosRecebidos.Count == 0 && Vm.EnviosEmAndamento.Count == 0)
        {
            var titulo = Ui.Texto(Vm.RecebimentoLigado ? "Nenhum arquivo recebido" : "Recebimento desligado", Tipo.TitleMedium, M3.OnSurface);
            var dica = Ui.Texto(Vm.RecebimentoLigado ? "O que os participantes enviarem aparece aqui" : "Ligue em Ferramentas, Configurações, para os participantes enviarem",
                Tipo.BodyMedium, M3.OnSurfaceVariant);
            dica.TextAlignment = TextAlignment.Center;
            dica.TextWrapping = TextWrapping.Wrap;
            dica.MaxWidth = 260;
            var col = Ui.Coluna(10, Ui.Icone("download", 40, false, M3.OnSurfaceVariant).Centro(), titulo.Centro(), dica.Centro());
            col.VerticalAlignment = VerticalAlignment.Center;
            grade.Children.Add(col.NaLinha(1));
        }
        else
        {
            var lista = new StackPanel { Spacing = 10, Padding = new Thickness(16, 0, 16, 0) };
            foreach (var e in Vm.EnviosEmAndamento) lista.Children.Add(Andamento(e));
            foreach (var a in Vm.ArquivosRecebidos) lista.Children.Add(Cartao(a));
            grade.Children.Add(new ScrollViewer { Content = lista }.NaLinha(1));
        }
        var salvar = new Botao("Salvar todos em…", SalvarTodos, altura: 44, larguraMinima: 300, ativo: Vm.ArquivosRecebidos.Count > 0)
        { HorizontalAlignment = HorizontalAlignment.Center };
        var rodape = Ui.Coluna(10, Ui.Divisor(), salvar);
        rodape.Padding = new Thickness(16, 12, 16, 16);
        grade.Children.Add(rodape.NaLinha(2));
        return grade;
    }

    private async void SalvarTodos()
    {
        if (await ctx.EscolherPasta() is { } pasta) Vm.CopiarRecebidos(Vm.ArquivosRecebidos, pasta);
    }

    private async void SalvarUm(ArquivoRecebido a)
    {
        if (await ctx.SalvarComo(a.Nome) is { } destino)
        {
            // O seletor já perguntou se pode substituir: o arquivo escolhido é tirado antes da cópia.
            try { if (File.Exists(destino)) File.Delete(destino); } catch { }
            Vm.CopiarRecebidos(new[] { a }, System.IO.Path.GetDirectoryName(destino)!, System.IO.Path.GetFileName(destino));
        }
    }

    private static FrameworkElement Cabeca(string nome, string detalhe)
    {
        var n = Ui.Texto(nome, Tipo.BodyLarge, M3.OnSurface).UmaLinha();
        n.TextTrimming = TextTrimming.CharacterEllipsis;
        n.Ajuda(nome);
        var textos = Ui.Coluna(2, n, Ui.Texto(detalhe, Tipo.BodySmall, M3.OnSurfaceVariant).UmaLinha());
        textos.VerticalAlignment = VerticalAlignment.Center;
        var g = Layout.Grade("auto,*").Com(Miniatura(), textos.Coluna(1));
        g.ColumnSpacing = 12;
        return g;
    }

    private FrameworkElement Cartao(ArquivoRecebido a)
    {
        var botoes = Ui.Linha(8,
            new Botao("Abrir", () => ctx.AbrirArquivo(a.Caminho), variante: VarianteDoBotao.Tonal, altura: 36),
            new Botao("Salvar em…", () => SalvarUm(a), variante: VarianteDoBotao.Contorno, altura: 36));
        var col = Ui.Coluna(10, Cabeca(a.Nome, $"{a.De} · {TamanhoDeArquivo.Formatar(a.Tamanho)} · {a.RecebidoEm:HH:mm}"), botoes);
        return Ui.Superficie(col, M3.SurfaceContainerHigh, 20, new Thickness(16, 14, 16, 14));
    }

    private static FrameworkElement Andamento(EnvioEmAndamento e)
    {
        var porcento = Ui.Texto($"{(int)(e.Fracao * 100)}%", Tipo.BodySmall, M3.OnSurfaceVariant);
        var linha = Layout.Grade("*,auto").Com(Ui.Texto("Recebendo…", Tipo.BodySmall, M3.OnSurfaceVariant), porcento.Coluna(1));
        var barra = new ProgressBar { Value = e.Fracao * 100, Maximum = 100, Foreground = M3.Primary, Background = M3.SurfaceContainerHighest };
        var col = Ui.Coluna(10, Cabeca(e.Nome, $"{e.De} · {TamanhoDeArquivo.Formatar(e.Tamanho)}"), Ui.Coluna(6, linha, barra));
        return Ui.Superficie(col, M3.SurfaceContainerHigh, 20, new Thickness(16, 14, 16, 14));
    }
}

/// "Configurações" de Ferramentas (`ConfiguracoesDeRecebimentoView`): liga o recebimento e escolhe o
/// tamanho máximo por arquivo.
public sealed class PainelConfiguracoes : IPainelLateral
{
    private readonly Contexto ctx;
    private readonly StackPanel col = new() { Spacing = 20, Padding = new Thickness(16, 0, 16, 16) };
    public FrameworkElement Raiz { get; }

    public PainelConfiguracoes(Contexto ctx)
    {
        this.ctx = ctx;
        Raiz = new ScrollViewer { Content = col };
        Atualizar();
    }

    public void Atualizar()
    {
        var vm = ctx.Vm;
        col.Children.Clear();
        var alternancia = new LinhaDeAlternancia("Receber arquivos dos participantes", vm.RecebimentoLigado, v => vm.RecebimentoLigado = v, icone: "description")
        { Margin = new Thickness(-8, 0, -8, 0) };
        col.Children.Add(Bloco("Recebimento de arquivos", alternancia));
        // O tamanho só faz sentido com o recebimento ligado: desligado, o bloco some.
        if (!vm.RecebimentoLigado) return;
        var grade = new Grid { ColumnSpacing = 8, RowSpacing = 8, Padding = new Thickness(0, 12, 0, 12) };
        var limites = UploadReceiverService.LimitesPermitidos;
        const int colunas = 3;
        for (var c = 0; c < colunas; c++) grade.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        for (var i = 0; i < limites.Length; i++)
        {
            if (i % colunas == 0) grade.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var limite = limites[i];
            var ativo = vm.LimiteDeRecebimento == limite;
            var texto = new TextBlock
            {
                Text = UploadReceiverService.Formatar(limite), FontFamily = M3.FonteDeTexto(ativo ? 500 : 400), FontSize = 14,
                Foreground = ativo ? M3.OnSecondaryContainer : M3.OnSurface, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            };
            var b = new Clicavel(texto, ativo ? M3.OnSecondaryContainer : M3.OnSurface, new CornerRadius(18))
            {
                Height = 36,
                Background = ativo ? M3.SecondaryContainer : M3.Transparente,
                BorderBrush = M3.Outline,
                BorderThickness = new Thickness(ativo ? 0 : 1.5),
                AoClicar = () => vm.LimiteDeRecebimento = limite,
            };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(b, texto.Text);
            Grid.SetColumn(b, i % colunas);
            Grid.SetRow(b, i / colunas);
            grade.Children.Add(b);
        }
        col.Children.Add(Bloco("Tamanho máximo por arquivo", grade));
    }

    /// Um bloco com título e um cartão tonal, como as seções de ajustes do Meet.
    private static FrameworkElement Bloco(string titulo, UIElement conteudo)
    {
        var t = Ui.Texto(titulo, Tipo.LabelLarge, M3.OnSurfaceVariant);
        t.Margin = new Thickness(4, 0, 4, 0);
        return Ui.Coluna(8, t, Ui.Superficie(conteudo, M3.SurfaceContainer, 20, new Thickness(12, 4, 12, 4)));
    }
}
