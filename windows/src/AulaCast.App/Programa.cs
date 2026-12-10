using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;

namespace AulaCast.App;

/// Ponto de entrada próprio: o app não tem App.xaml (telas em código, ADR-015), então o Main gerado
/// pelo compilador de XAML fica desligado (`DISABLE_XAML_GENERATED_MAIN`).
public static class Programa
{
    [STAThread]
    public static void Main(string[] args)
    {
        WinRT.ComWrappersSupport.InitializeComWrappers();
        Application.Start(parametros =>
        {
            var contexto = new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread());
            SynchronizationContext.SetSynchronizationContext(contexto);
            new App();
        });
    }
}
