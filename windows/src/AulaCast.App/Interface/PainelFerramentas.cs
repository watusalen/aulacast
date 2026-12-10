using AulaCast.Core;
using AulaCast.Core.Jogo;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace AulaCast.App.Interface;

/// Lista das ferramentas recolhidas no botão "Ferramentas" (`FerramentasPanelView`), como as
/// "Ferramentas de reunião" do Meet: um cartão por ferramenta, com ícone, título, descrição, aviso e seta.
public sealed class PainelFerramentas : IPainelLateral
{
    private readonly Contexto ctx;
    private MainViewModel Vm => ctx.Vm;
    private readonly StackPanel cartoes = new() { Spacing = 8, Padding = new Thickness(16, 0, 16, 16) };

    public FrameworkElement Raiz { get; }

    public PainelFerramentas(Contexto ctx)
    {
        this.ctx = ctx;
        Raiz = new ScrollViewer { Content = cartoes };
        Atualizar();
    }

    public void Atualizar()
    {
        var linhas = Vm.LinhasDosAlunos;
        var abertas = Vm.Enquetes.Abertas;
        var maos = linhas.Count(l => l.MaoLevantada);
        var jogo = Vm.Jogo;
        cartoes.Children.Clear();
        cartoes.Children.Add(Cartao(Aba.Alunos, "group", "Participantes", $"{linhas.Count} na sala", maos > 0 ? maos : null, maos > 0));
        cartoes.Children.Add(Cartao(Aba.Arquivos, "attach_file", "Arquivos", "Compartilhe e receba arquivos",
            Vm.ArquivosRecebidos.Count == 0 ? null : Vm.ArquivosRecebidos.Count, false));
        cartoes.Children.Add(Cartao(Aba.Enquete, "bar_chart", "Enquetes",
            abertas.Count == 0 ? "Pergunte e veja as respostas" : abertas.Count == 1 ? "1 enquete aberta" : $"{abertas.Count} enquetes abertas",
            abertas.Count == 0 ? null : abertas.Count, false));
        cartoes.Children.Add(Cartao(Aba.Jogo, "gamepad", "Jogos",
            !jogo.Habilitado ? "Desligado" : jogo.Resumo.Jogando > 0 ? $"Ligado · {jogo.Resumo.Jogando} jogando" : "Ligado",
            jogo.Habilitado && jogo.Resumo.Jogando > 0 ? jogo.Resumo.Jogando : null, false));
        cartoes.Children.Add(Cartao(Aba.Configuracoes, "tune", "Configurações", "Recebimento de arquivos", null, false));
    }

    private FrameworkElement Cartao(Aba destino, string icone, string titulo, string descricao, int? aviso, bool atencao)
    {
        var quadrado = new Grid { Width = 40, Height = 40, Background = M3.SecondaryContainer, CornerRadius = new CornerRadius(M3.Canto.Medio) };
        quadrado.Children.Add(Ui.Icone(icone, 22, false, M3.OnSecondaryContainer).Centro());
        var textos = Ui.Coluna(2, Ui.Texto(titulo, Tipo.TitleSmall, M3.OnSurface), Ui.Texto(descricao, Tipo.BodySmall, M3.OnSurfaceVariant).UmaLinha());
        textos.VerticalAlignment = VerticalAlignment.Center;
        var fim = Ui.Linha(14);
        fim.VerticalAlignment = VerticalAlignment.Center;
        if (aviso is { } n) fim.Children.Add(Ui.Pilula(n.ToString(), atencao ? M3.AtencaoForte : M3.Primary, atencao ? M3.OnAtencaoForte : M3.OnPrimary));
        fim.Children.Add(Ui.Icone("chevron_right", 22, false, M3.OnSurfaceVariant));
        var linha = Layout.Grade("auto,*,auto").Com(quadrado, textos.Coluna(1), fim.Coluna(2));
        linha.ColumnSpacing = 14;
        linha.Padding = new Thickness(14, 12, 14, 12);
        var botao = new Clicavel(linha, M3.OnSurface, new CornerRadius(20)) { Background = M3.SurfaceContainer, AoClicar = () => ctx.IrPara(destino) };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(botao, $"{titulo}. {descricao}");
        return botao;
    }
}
