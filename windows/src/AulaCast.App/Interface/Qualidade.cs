using AulaCast.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace AulaCast.App.Interface;

/// Qualidade da transmissão (`QualitySettingsView`): resolução e quadros por segundo; cada ajuste vale
/// na hora, inclusive no ar, então não há o que confirmar.
public static class Qualidade
{
    public static FrameworkElement Montar(Contexto ctx)
    {
        var raiz = new StackPanel { Spacing = 20, Padding = new Thickness(24), Width = 340, Background = M3.SurfaceContainerHigh };
        void Refazer()
        {
            raiz.Children.Clear();
            raiz.Children.Add(Ui.Coluna(10,
                Ui.Texto("Resolução", Tipo.LabelLarge, M3.OnSurfaceVariant),
                GrupoConectado(new[] { (VideoResolution.P720, "720p"), (VideoResolution.P1080, "1080p") }, ctx.Captura.Resolution,
                    v => { ctx.Captura.Resolution = v; Refazer(); })));
            // 60 fps saiu da lista no Mac: testado em sala, piorou (a rede é o gargalo).
            raiz.Children.Add(Ui.Coluna(10,
                Ui.Texto("Quadros por segundo", Tipo.LabelLarge, M3.OnSurfaceVariant),
                GrupoConectado(new[] { (15, "15"), (30, "30"), (45, "45") }, ctx.Captura.FrameRate,
                    v => { ctx.Captura.FrameRate = v; Refazer(); })));
        }
        Refazer();
        return raiz;
    }

    /// Botões conectados do M3 Expressive (`M3GrupoConectado`): lado a lado com 2 de espaço, cantos
    /// externos redondos e internos de 8; o escolhido vira pílula preenchida com um "check".
    public static FrameworkElement GrupoConectado<T>(IReadOnlyList<(T Valor, string Rotulo)> opcoes, T selecao, Action<T> escolher)
    {
        var grade = new Grid { ColumnSpacing = 2 };
        for (var i = 0; i < opcoes.Count; i++)
        {
            grade.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var (valor, rotulo) = opcoes[i];
            var escolhido = EqualityComparer<T>.Default.Equals(valor, selecao);
            double externo = 20, interno = escolhido ? 20 : M3.Canto.Pequeno;
            var canto = new CornerRadius(i == 0 ? externo : interno, i == opcoes.Count - 1 ? externo : interno,
                i == opcoes.Count - 1 ? externo : interno, i == 0 ? externo : interno);
            var frente = escolhido ? M3.OnSecondaryContainer : M3.OnSurface;
            var conteudo = Ui.Linha(6);
            conteudo.HorizontalAlignment = HorizontalAlignment.Center;
            conteudo.VerticalAlignment = VerticalAlignment.Center;
            if (escolhido) conteudo.Children.Add(Ui.Icone("check", 18, false, frente).Centro());
            conteudo.Children.Add(Ui.Texto(rotulo, Tipo.LabelLarge, frente).UmaLinha().Centro());
            var forma = new Border
            {
                Height = 40, CornerRadius = canto, Child = conteudo,
                Background = escolhido ? M3.SecondaryContainer : M3.SurfaceContainerHighest,
            };
            var c = new Clicavel(forma, frente, canto) { AoClicar = () => escolher(valor) };
            c.Ajuda(rotulo);
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetItemStatus(c, escolhido ? "selecionado" : "");
            grade.Children.Add(c.Coluna(i));
        }
        return grade;
    }
}
