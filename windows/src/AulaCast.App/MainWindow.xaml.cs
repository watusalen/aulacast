using Microsoft.UI.Xaml;

namespace AulaCast.App;

public sealed partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
    }

    public FrameworkElement Conteudo => Raiz;
}
