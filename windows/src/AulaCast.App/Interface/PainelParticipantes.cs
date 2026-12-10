using AulaCast.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Shapes;

namespace AulaCast.App.Interface;

/// Participantes (`StudentListView`), no desenho da lista de Pessoas do Meet: avatar com as iniciais,
/// nome e uma linha de apoio; quem levantou a mão sobe para o topo, na ordem em que levantou.
public sealed class PainelParticipantes : IPainelLateral
{
    private readonly Contexto ctx;
    private MainViewModel Vm => ctx.Vm;
    private readonly ContentControl raiz = new() { HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch };
    private bool copiado;

    public FrameworkElement Raiz => raiz;

    public PainelParticipantes(Contexto ctx)
    {
        this.ctx = ctx;
        Atualizar();
    }

    public void Atualizar()
    {
        var alunos = Vm.LinhasDosAlunos;
        if (alunos.Count == 0) { raiz.Content = Vazio(); return; }

        // O que importa saber de relance: quantos estão de fato vendo a transmissão.
        var resumo = Ui.Linha(8, Ui.Icone("visibility", 18, true, M3.Tertiary), Ui.Texto(Resumo(alunos), Tipo.LabelLarge, M3.OnSurfaceVariant));
        resumo.Margin = new Thickness(24, 0, 24, 0);
        resumo.Ajuda("Olho aberto: vendo a transmissão. Olho cortado: conectado, mas em outra janela ou aba.");
        var lista = new StackPanel { Padding = new Thickness(8, 0, 8, 12) };
        foreach (var a in alunos) lista.Children.Add(Linha(a));
        var grade = Layout.Grade("*", "auto,*").Com(resumo, new ScrollViewer { Content = lista }.NaLinha(1));
        grade.RowSpacing = 8;
        grade.Padding = new Thickness(0, 4, 0, 0);
        raiz.Content = grade;
    }

    private static string Apoio(LinhaDoAluno a)
    {
        var base_ = a.AVista ? "Vendo a transmissão" : "Em outra janela ou aba";
        return a.Conexoes > 1 ? $"{base_} · {a.Conexoes} conexões" : base_;
    }

    private static string Resumo(IReadOnlyList<LinhaDoAluno> alunos)
    {
        var total = alunos.Count;
        var vendo = alunos.Count(a => a.AVista);
        if (vendo == total) return total == 1 ? "1 participante, vendo a transmissão" : $"Todos os {total} vendo a transmissão";
        return $"{vendo} de {total} vendo a transmissão";
    }

    /// O fundo é o botão da linha inteira; o conteúdo vai por cima e só a mão recebe clique (um botão
    /// dentro do outro faria abaixar a mão abrir o perfil, como no Mac).
    private FrameworkElement Linha(LinhaDoAluno a)
    {
        var fundo = new Clicavel(new Grid(), M3.OnSurface, new CornerRadius(M3.Canto.Medio)) { AoClicar = () => Vm.AlunoAberto = a.PessoaId };
        fundo.Ajuda($"IP {a.Ip}");
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(fundo, $"{a.Nome}, {Apoio(a)}");
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetHelpText(fundo, $"Abre o perfil de {a.Nome}");

        var avatar = Avatar.DeIniciais(a.Nome);
        avatar.Opacity = a.AVista ? 1 : 0.55;
        var textos = Ui.Coluna(0, Ui.Texto(a.Nome, Tipo.BodyLarge, M3.OnSurface).UmaLinha(), Ui.Texto(Apoio(a), Tipo.BodyMedium, M3.OnSurfaceVariant).UmaLinha());
        textos.VerticalAlignment = VerticalAlignment.Center;
        var fim = Ui.Linha(16);
        fim.VerticalAlignment = VerticalAlignment.Center;
        if (a.MaoLevantada)
            fim.Children.Add(new BotaoDeIcone("back_hand", () => Vm.LowerHand(a.ConexoesComMao), VarianteDoIcone.Atencao, 36,
                iconePreenchido: true, ajuda: "Abaixar a mão"));
        var olho = Ui.Icone(a.AVista ? "visibility" : "visibility_off", 20, a.AVista, a.AVista ? M3.Tertiary : M3.Outline);
        olho.IsHitTestVisible = false;
        fim.Children.Add(olho);
        avatar.IsHitTestVisible = false;
        textos.IsHitTestVisible = false;
        var conteudo = Layout.Grade("auto,*,auto").Com(avatar, textos.Coluna(1), fim.Coluna(2));
        conteudo.ColumnSpacing = 16;
        conteudo.Padding = new Thickness(16, 8, 16, 8);
        var linha = new Grid();
        linha.Children.Add(fundo);
        linha.Children.Add(conteudo);
        return linha;
    }

    /// Ninguém entrou ainda: o que fazer e o atalho para isso (o "Adicionar pessoas" do Meet).
    private FrameworkElement Vazio()
    {
        var titulo = Ui.Texto("Ninguém entrou ainda", Tipo.TitleMedium, M3.OnSurface);
        var dica = Ui.Texto("Peça aos participantes para digitar no navegador:", Tipo.BodyMedium, M3.OnSurfaceVariant);
        var endereco = Ui.Texto(Vm.DisplayAddress, Tipo.BodyLarge, M3.OnSurface, 500, 22);
        endereco.IsTextSelectionEnabled = true;
        endereco.FontFeatures();
        foreach (var t in new[] { titulo, dica }) { t.TextAlignment = TextAlignment.Center; t.TextWrapping = TextWrapping.Wrap; }
        var col = Ui.Coluna(14,
            Ui.Icone("group", 44, false, M3.OnSurfaceVariant).Centro(), titulo.Centro(), dica.Centro(), endereco.Centro(),
            new Botao(copiado ? "Link copiado" : "Copiar link", Copiar, copiado ? "check" : "content_copy", VarianteDoBotao.Tonal).Centro());
        col.Padding = new Thickness(24);
        col.VerticalAlignment = VerticalAlignment.Center;
        return col;
    }

    private void Copiar()
    {
        ctx.Copiar(Vm.ServerURLString);
        copiado = true;
        Atualizar();
        var t = ctx.Fila.CreateTimer();
        t.Interval = TimeSpan.FromSeconds(1.6);
        t.IsRepeating = false;
        t.Tick += (_, _) => { t.Stop(); copiado = false; Atualizar(); };
        t.Start();
    }
}

/// Avatar circular com as iniciais, na cor escolhida pelo nome (`AvatarDeIniciais`): cada pessoa fica
/// sempre com a mesma cor, como os avatares sem foto do Google.
public static class Avatar
{
    private static readonly (uint FundoClaro, uint FundoEscuro, uint FrenteClara, uint FrenteEscura)[] Paleta =
    {
        (0xD3E3FD, 0x0842A0, 0x041E49, 0xD3E3FD),
        (0xC4EED0, 0x0F5223, 0x072711, 0xC4EED0),
        (0xFFDF99, 0x5C4300, 0x261A00, 0xFFDF99),
        (0xFFDAD6, 0x8C1D18, 0x410002, 0xFFDAD6),
        (0xE8DEF8, 0x4A4458, 0x1D192B, 0xE8DEF8),
        (0xC2E7FF, 0x004A77, 0x001D35, 0xC2E7FF),
    };

    public static string Iniciais(string nome)
    {
        var partes = nome.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var letras = new List<string>();
        if (partes.Length > 0) letras.Add(char.ConvertFromUtf32(char.ConvertToUtf32(partes[0], 0)));
        if (partes.Length > 1) letras.Add(char.ConvertFromUtf32(char.ConvertToUtf32(partes[^1], 0)));
        return string.Concat(letras).ToUpperInvariant();
    }

    /// Soma estável dos escalares Unicode do nome, como no Mac (mesma cor nos dois apps).
    public static int Indice(string nome)
    {
        long soma = 0;
        foreach (var r in nome.EnumerateRunes()) soma += r.Value;
        return (int)(soma % Paleta.Length);
    }

    public static FrameworkElement DeIniciais(string nome, double tamanho = 40, Tipo tipo = Tipo.TitleMedium)
    {
        var (fc, fe, tc, te) = Paleta[Indice(nome)];
        var g = new Grid { Width = tamanho, Height = tamanho };
        g.Children.Add(new Ellipse { Fill = M3.Pincel(M3.Hex(fc, fe)) });
        g.Children.Add(Ui.Texto(Iniciais(nome), tipo, M3.Pincel(M3.Hex(tc, te))).Centro());
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetAccessibilityView(g, Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw);
        return g;
    }
}
