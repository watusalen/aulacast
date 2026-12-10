using System.Diagnostics;
using AulaCast.Core;
using Microsoft.Win32;

namespace AulaCast.Plataforma;

/// Fatos do computador para o arquivo da sessão: modelo (BIOS no registro) e Wi-Fi (`netsh`).
public static class InformacoesDoPC
{
    public static void Ligar()
    {
        SessionEnvironment.ModeloDoPC = Modelo;
        SessionEnvironment.Wifi = Wifi;
    }

    public static string Modelo()
    {
        try
        {
            using var bios = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\BIOS");
            var fabricante = (bios?.GetValue("SystemManufacturer") as string)?.Trim();
            var produto = (bios?.GetValue("SystemProductName") as string)?.Trim();
            var nome = string.Join(" ", new[] { fabricante, produto }.Where(s => !string.IsNullOrEmpty(s)));
            return nome.Length > 0 ? nome : "desconhecido";
        }
        catch { return "desconhecido"; }
    }

    public static Dictionary<string, object?>? Wifi()
    {
        try
        {
            var info = new ProcessStartInfo("netsh", "wlan show interfaces")
            {
                RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true,
            };
            using var p = Process.Start(info);
            if (p == null) return null;
            var saida = p.StandardOutput.ReadToEnd();
            p.WaitForExit(2000);
            return WifiDoNetsh.Ler(saida);
        }
        catch { return null; }
    }
}
