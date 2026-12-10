using AulaCast.Core;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;

namespace AulaCast.App.Interface;

/// Snackbar do Material 3 (`M3Snackbar`), não modal, no pé da janela: só o texto, centralizado, sem
/// botão. Avisa que a lista de presença ou as enquetes foram salvas. Com o mouse em cima não some;
/// com arquivo, a superfície inteira o mostra no Explorador.
public sealed class Snackbar : Grid
{
    private readonly Contexto ctx;
    private AvisoDaChamada? mostrado;
    private DispatcherQueueTimerSeguro? contagem;
    private bool mouseSobre, jaPassouOMouse;
    /// Segundos até sumir sozinho, e depois que o mouse sai de cima.
    private const double Duracao = 3, DuracaoAposSair = 3;

    public Snackbar(Contexto ctx)
    {
        this.ctx = ctx;
        VerticalAlignment = VerticalAlignment.Bottom;
        HorizontalAlignment = HorizontalAlignment.Center;
        Margin = new Thickness(0, 0, 0, 96);
        Atualizar();
    }

    public void Atualizar()
    {
        var aviso = ctx.Vm.AvisoDaChamada;
        if (aviso == mostrado) return;
        mostrado = aviso;
        contagem?.Parar();
        contagem = null;
        mouseSobre = false;
        jaPassouOMouse = false;
        Children.Clear();
        if (aviso == null) return;
        var balao = Balao(aviso);
        Children.Add(balao);
        Contar();
        if (ctx.Estatico || !Animacoes.Ligadas) return;
        // Entra devagar (500 ms, curva "emphasized decelerate") e de pouco longe.
        balao.Opacity = 0;
        balao.RenderTransform = new TranslateTransform { Y = 16 };
        var sb = new Storyboard();
        var facil = new CubicEase { EasingMode = EasingMode.EaseOut };
        var a = new DoubleAnimation { To = 1, Duration = TimeSpan.FromMilliseconds(500), EasingFunction = facil };
        Storyboard.SetTarget(a, balao); Storyboard.SetTargetProperty(a, "Opacity");
        var b = new DoubleAnimation { To = 0, Duration = TimeSpan.FromMilliseconds(500), EasingFunction = facil };
        Storyboard.SetTarget(b, balao); Storyboard.SetTargetProperty(b, "(UIElement.RenderTransform).(TranslateTransform.Y)");
        sb.Children.Add(a); sb.Children.Add(b);
        sb.Begin();
    }

    /// O mouse em cima segura o aviso; ao sair, ele some em instantes.
    private void Contar()
    {
        contagem?.Parar();
        contagem = null;
        if (mouseSobre || ctx.Estatico) return;
        var alvo = mostrado;
        DispatcherQueueTimerSeguro? t = null;
        t = new DispatcherQueueTimerSeguro(ctx, TimeSpan.FromSeconds(jaPassouOMouse ? DuracaoAposSair : Duracao), () =>
        {
            t?.Parar();
            if (ctx.Vm.AvisoDaChamada == alvo) ctx.Vm.AvisoDaChamada = null;
        });
        contagem = t;
    }

    private FrameworkElement Balao(AvisoDaChamada aviso)
    {
        var texto = Ui.Texto(aviso.Texto, Tipo.BodySmall, M3.InverseOnSurface);
        texto.TextAlignment = TextAlignment.Center;
        texto.TextWrapping = TextWrapping.Wrap;
        texto.VerticalAlignment = VerticalAlignment.Center;
        var superficie = new Grid
        {
            MaxWidth = 420,
            MinHeight = 40,
            Padding = new Thickness(20, 10, 20, 10),
            Background = M3.InverseSurface,
            CornerRadius = new CornerRadius(M3.Canto.ExtraPequeno),
            // Elevação nível 3 do M3.
            Shadow = new ThemeShadow(),
            Translation = new System.Numerics.Vector3(0, 0, 24),
        };
        superficie.Children.Add(texto);
        superficie.PointerEntered += (_, _) => { mouseSobre = true; jaPassouOMouse = true; Contar(); };
        superficie.PointerExited += (_, _) => { mouseSobre = false; Contar(); };
        if (aviso.Arquivo is not { } arquivo)
        {
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(superficie, aviso.Texto);
            return superficie;
        }
        var botao = new Clicavel(superficie, M3.InverseOnSurface, new CornerRadius(M3.Canto.ExtraPequeno))
        {
            EscalaAoApertar = 1,
            AoClicar = () => { ctx.AbrirNoExplorador(arquivo); ctx.Vm.AvisoDaChamada = null; },
        };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(botao, aviso.Texto);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetHelpText(botao, "Mostra o arquivo no Explorador");
        return botao;
    }
}
