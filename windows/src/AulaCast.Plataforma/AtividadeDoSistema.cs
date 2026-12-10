using System.Runtime.InteropServices;
using AulaCast.Core;

namespace AulaCast.Plataforma;

/// Mantém a transmissão viva com o AulaCast fora de foco (`SystemActivityService` do Mac, que desliga
/// o App Nap). No Windows: um pedido de energia "sistema em uso", para o PC não dormir no meio da
/// transmissão. A tela pode apagar, como no Mac.
public sealed class AtividadeDoSistema : IAtividadeDoSistema, IDisposable
{
    private IntPtr pedido;
    private IntPtr textoDoMotivo;

    public bool IsHoldingActivity => pedido != IntPtr.Zero;

    public void BeginTransmission(string reason)
    {
        if (pedido != IntPtr.Zero) return;
        textoDoMotivo = Marshal.StringToHGlobalUni(reason);
        var contexto = new Nativo.REASON_CONTEXT { Version = 0, Flags = 1 /* SIMPLE_STRING */, SimpleReasonString = textoDoMotivo };
        var h = Nativo.PowerCreateRequest(ref contexto);
        if (h == IntPtr.Zero || h == new IntPtr(-1)) { Liberar(); return; }
        Nativo.PowerSetRequest(h, Nativo.PowerRequestSystemRequired);
        pedido = h;
    }

    public void EndTransmission()
    {
        if (pedido == IntPtr.Zero) return;
        Nativo.PowerClearRequest(pedido, Nativo.PowerRequestSystemRequired);
        Nativo.CloseHandle(pedido);
        pedido = IntPtr.Zero;
        Liberar();
    }

    private void Liberar()
    {
        if (textoDoMotivo != IntPtr.Zero) Marshal.FreeHGlobal(textoDoMotivo);
        textoDoMotivo = IntPtr.Zero;
    }

    public void Dispose() => EndTransmission();
}
