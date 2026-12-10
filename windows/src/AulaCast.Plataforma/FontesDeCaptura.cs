using System.Diagnostics;
using AulaCast.Core;

namespace AulaCast.Plataforma;

/// Monitores e janelas que podem ser transmitidos (`ShareableContentFetcher` do Mac). Nome no formato
/// do Mac: "Monitor N (LxA)" e "[App] Título".
public static class FontesDeCaptura
{
    /// Uma janela de app no topo, com o que é preciso para listar, transmitir ou tapar.
    public sealed record Janela(IntPtr Hwnd, string Titulo, string App, string Executavel, uint Pid, Retangulo Moldura);

    public static List<DisplaySource> Listar()
    {
        var fontes = new List<DisplaySource>();
        var n = 0;
        foreach (var (hmon, r) in Monitores())
        {
            n++;
            fontes.Add(new DisplaySource($"display-{hmon.ToInt64()}", $"Monitor {n} ({r.Largura}x{r.Altura})", CaptureSourceType.Display,
                hmon.ToInt64(), null, r.Largura, r.Altura));
        }
        foreach (var j in Janelas().Where(j => j.Titulo.Length > 0 && j.Moldura.Largura >= 60 && j.Moldura.Altura >= 40))
            fontes.Add(new DisplaySource($"window-{j.Hwnd.ToInt64()}", $"[{j.App}] {j.Titulo}", CaptureSourceType.Window,
                j.Hwnd.ToInt64(), j.Executavel, j.Moldura.Largura, j.Moldura.Altura));
        return fontes;
    }

    public static List<(IntPtr Hmonitor, Retangulo Retangulo)> Monitores()
    {
        var lista = new List<(IntPtr, Retangulo)>();
        Nativo.EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr h, IntPtr _, ref Nativo.RECT r, IntPtr _) =>
        {
            lista.Add((h, new Retangulo(r.Left, r.Top, r.Largura, r.Altura)));
            return true;
        }, IntPtr.Zero);
        return lista;
    }

    /// Janelas de app visíveis, da frente para trás (a ordem Z do Windows).
    public static List<Janela> Janelas(bool incluirMinimizadas = false)
    {
        var lista = new List<Janela>();
        var shell = Nativo.GetShellWindow();
        var nomes = new Dictionary<uint, (string App, string Exe)>();
        Nativo.EnumWindows((hwnd, _) =>
        {
            if (hwnd == shell || !Nativo.IsWindowVisible(hwnd) || Nativo.Escondida(hwnd)) return true;
            if (!incluirMinimizadas && Nativo.IsIconic(hwnd)) return true;
            var ex = Nativo.GetWindowLongPtr(hwnd, Nativo.GWL_EXSTYLE).ToInt64();
            if ((ex & Nativo.WS_EX_TOOLWINDOW) != 0 || Nativo.GetWindow(hwnd, Nativo.GW_OWNER) != IntPtr.Zero) return true;
            Nativo.GetWindowThreadProcessId(hwnd, out var pid);
            if (!nomes.TryGetValue(pid, out var dono))
            {
                var exe = Nativo.Executavel(pid) ?? "";
                dono = (NomeDoApp(exe, pid), exe);
                nomes[pid] = dono;
            }
            var m = Nativo.Moldura(hwnd);
            lista.Add(new Janela(hwnd, Nativo.Titulo(hwnd), dono.App, dono.Exe, pid, new Retangulo(m.Left, m.Top, m.Largura, m.Altura)));
            return true;
        }, IntPtr.Zero);
        return lista;
    }

    /// Nome de exibição do app (a descrição do executável, como no Gerenciador de Tarefas).
    public static string NomeDoApp(string exe, uint pid = 0)
    {
        try
        {
            if (exe.Length > 0)
            {
                var info = FileVersionInfo.GetVersionInfo(exe);
                if (!string.IsNullOrWhiteSpace(info.FileDescription)) return info.FileDescription.Trim();
                return Path.GetFileNameWithoutExtension(exe);
            }
            return Process.GetProcessById((int)pid).ProcessName;
        }
        catch { return "App"; }
    }

    /// Apps com janela aberta, um por executável (para a lista de apps a ocultar).
    public static List<HiddenApp> AppsAbertos() => Janelas(incluirMinimizadas: true)
        .Where(j => j.Executavel.Length > 0 && j.Pid != (uint)Environment.ProcessId)
        .GroupBy(j => j.Executavel, StringComparer.OrdinalIgnoreCase)
        .Select(g => new HiddenApp(g.Key, g.First().App))
        .ToList();

    public static bool JanelaExiste(IntPtr hwnd) => Nativo.IsWindow(hwnd) && !Nativo.IsIconic(hwnd);
}
