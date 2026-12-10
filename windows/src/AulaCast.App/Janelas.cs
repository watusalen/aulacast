using System.Runtime.InteropServices;
using Microsoft.UI.Xaml;

namespace AulaCast.App;

/// O que a WinUI não expõe: a escala de DPI e o menu da janela (Alt+Espaço), onde ficam os itens do
/// menu do app do Mac ("Sobre o AulaCast" e "Mostrar pasta de dados").
public static class Janelas
{
    public static IntPtr Hwnd(Window w) => WinRT.Interop.WindowNative.GetWindowHandle(w);

    public static double Escala(Window w)
    {
        var dpi = GetDpiForWindow(Hwnd(w));
        return dpi == 0 ? 1 : dpi / 96.0;
    }

    public sealed record ItemDoMenu(string Texto, Action Acao);

    private static readonly Dictionary<IntPtr, (SUBCLASSPROC Proc, Dictionary<uint, Action> Acoes)> instalados = new();
    private const uint WM_SYSCOMMAND = 0x0112, MF_STRING = 0, MF_SEPARATOR = 0x800;

    /// Põe os itens no topo do menu da janela, com um separador antes dos itens do sistema.
    /// `null` na lista vira separador.
    public static void InstalarNoMenuDaJanela(Window w, params ItemDoMenu?[] itens)
    {
        var hwnd = Hwnd(w);
        var menu = GetSystemMenu(hwnd, false);
        if (menu == IntPtr.Zero) return;
        var acoes = new Dictionary<uint, Action>();
        uint posicao = 0, id = 0x1000; // ids abaixo de 0xF000 e múltiplos de 16 (o sistema usa os 4 bits baixos)
        foreach (var item in itens)
        {
            if (item == null) { InsertMenu(menu, posicao++, 0x400 | MF_SEPARATOR, UIntPtr.Zero, null); continue; }
            InsertMenu(menu, posicao++, 0x400 | MF_STRING, (UIntPtr)id, item.Texto);
            acoes[id] = item.Acao;
            id += 0x10;
        }
        InsertMenu(menu, posicao, 0x400 | MF_SEPARATOR, UIntPtr.Zero, null);
        SUBCLASSPROC proc = (h, msg, wp, lp, _, _) =>
        {
            if (msg == WM_SYSCOMMAND && acoes.TryGetValue((uint)(wp.ToUInt64() & 0xFFF0), out var acao))
            {
                acao();
                return IntPtr.Zero;
            }
            return DefSubclassProc(h, msg, wp, lp);
        };
        instalados[hwnd] = (proc, acoes); // segura o delegate vivo
        SetWindowSubclass(hwnd, proc, 1, UIntPtr.Zero);
        w.Closed += (_, _) => { RemoveWindowSubclass(hwnd, proc, 1); instalados.Remove(hwnd); };
    }

    private delegate IntPtr SUBCLASSPROC(IntPtr hwnd, uint msg, UIntPtr wp, IntPtr lp, UIntPtr id, UIntPtr dados);
    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern IntPtr GetSystemMenu(IntPtr hwnd, bool reverter);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool InsertMenu(IntPtr menu, uint posicao, uint flags, UIntPtr id, string? texto);
    [DllImport("comctl32.dll")] private static extern bool SetWindowSubclass(IntPtr hwnd, SUBCLASSPROC proc, uint id, UIntPtr dados);
    [DllImport("comctl32.dll")] private static extern bool RemoveWindowSubclass(IntPtr hwnd, SUBCLASSPROC proc, uint id);
    [DllImport("comctl32.dll")] private static extern IntPtr DefSubclassProc(IntPtr hwnd, uint msg, UIntPtr wp, IntPtr lp);
}
