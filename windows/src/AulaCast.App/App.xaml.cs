using Microsoft.UI.Xaml;

namespace AulaCast.App;

public partial class App : Application
{
    private Window? janela;

    public App()
    {
        InitializeComponent();
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        var argumentos = Environment.GetCommandLineArgs();
        var i = Array.IndexOf(argumentos, "--capturas");
        if (i >= 0 && i + 1 < argumentos.Length)
        {
            // Modo do CI: desenha cada tela com dados de exemplo, salva PNG e fecha.
            _ = Capturas.ExecutarAsync(argumentos[i + 1]);
            return;
        }
        janela = new MainWindow();
        janela.Activate();
    }
}
