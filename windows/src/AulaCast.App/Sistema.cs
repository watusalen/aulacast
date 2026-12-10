using System.Diagnostics;

namespace AulaCast.App;

/// Ações que dependem do Windows (abrir configurações, reabrir o app, Explorador).
public static class Sistema
{
    /// Configurações > Privacidade e segurança > Captura de tela (o equivalente aos Ajustes do Mac).
    public static void AbrirConfiguracoesDeCaptura() => Abrir("ms-settings:privacy-graphicscaptureprogrammatic");

    public static void Abrir(string alvo)
    {
        try { Process.Start(new ProcessStartInfo(alvo) { UseShellExecute = true }); } catch { }
    }

    /// Mostra o arquivo selecionado no Explorador (a pasta, se for pasta).
    public static void MostrarNoExplorador(string caminho)
    {
        try
        {
            if (Directory.Exists(caminho)) Process.Start(new ProcessStartInfo("explorer.exe", $"\"{caminho}\"") { UseShellExecute = true });
            else Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{caminho}\"") { UseShellExecute = true });
        }
        catch { }
    }

    /// Abre uma nova cópia do AulaCast e fecha esta; se não der, avisa.
    public static void Reabrir(Action falhou)
    {
        try
        {
            var exe = Environment.ProcessPath;
            if (exe == null) { falhou(); return; }
            Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true });
            Microsoft.UI.Xaml.Application.Current.Exit();
        }
        catch { falhou(); }
    }
}
