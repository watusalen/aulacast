using System.Runtime.InteropServices;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX.Direct3D11;
using WinRT;

namespace AulaCast.Plataforma;

/// O que o Windows.Graphics.Capture precisa do Direct3D: um dispositivo e os itens de captura
/// criados a partir de um HWND ou HMONITOR (interop do Win32, como nos exemplos da Microsoft).
internal static class Direct3D
{
    [DllImport("d3d11.dll", ExactSpelling = true)]
    private static extern int D3D11CreateDevice(IntPtr adapter, int driverType, IntPtr software, uint flags,
        IntPtr featureLevels, uint numLevels, uint sdkVersion, out IntPtr device, out int featureLevel, out IntPtr context);

    [DllImport("d3d11.dll", ExactSpelling = true)]
    private static extern int CreateDirect3D11DeviceFromDXGIDevice(IntPtr dxgiDevice, out IntPtr graphicsDevice);

    private const int HARDWARE = 1, WARP = 5;
    private const uint BGRA_SUPPORT = 0x20, SDK_VERSION = 7;
    private static readonly Guid IDXGIDevice = new("54ec77fa-1377-44e6-8c32-88fd5f44c84c");
    private static readonly Guid IGraphicsCaptureItem = new("79C3F95B-31F7-4EC2-A464-632EF5D30760");

    [ComImport, Guid("3628E81B-3CAC-4C60-B7F4-23CE0E0C3356"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IGraphicsCaptureItemInterop
    {
        IntPtr CreateForWindow([In] IntPtr window, [In] ref Guid iid);
        IntPtr CreateForMonitor([In] IntPtr monitor, [In] ref Guid iid);
    }

    /// Dispositivo com a placa de vídeo; sem ela (máquina virtual, servidor), o WARP do Windows.
    public static IDirect3DDevice CriarDispositivo()
    {
        var hr = D3D11CreateDevice(IntPtr.Zero, HARDWARE, IntPtr.Zero, BGRA_SUPPORT, IntPtr.Zero, 0, SDK_VERSION, out var d3d, out _, out var ctx);
        if (hr < 0) hr = D3D11CreateDevice(IntPtr.Zero, WARP, IntPtr.Zero, BGRA_SUPPORT, IntPtr.Zero, 0, SDK_VERSION, out d3d, out _, out ctx);
        Marshal.ThrowExceptionForHR(hr);
        try
        {
            var iid = IDXGIDevice;
            Marshal.ThrowExceptionForHR(Marshal.QueryInterface(d3d, ref iid, out var dxgi));
            try
            {
                Marshal.ThrowExceptionForHR(CreateDirect3D11DeviceFromDXGIDevice(dxgi, out var inspectable));
                try { return MarshalInterface<IDirect3DDevice>.FromAbi(inspectable); }
                finally { Marshal.Release(inspectable); }
            }
            finally { Marshal.Release(dxgi); }
        }
        finally
        {
            Marshal.Release(d3d);
            if (ctx != IntPtr.Zero) Marshal.Release(ctx);
        }
    }

    public static GraphicsCaptureItem ItemDaJanela(IntPtr hwnd) => Criar(i => i.CreateForWindow(hwnd, ref Iid()));
    public static GraphicsCaptureItem ItemDoMonitor(IntPtr hmonitor) => Criar(i => i.CreateForMonitor(hmonitor, ref Iid()));

    private static Guid iidDoItem = IGraphicsCaptureItem;
    private static ref Guid Iid() => ref iidDoItem;

    private static GraphicsCaptureItem Criar(Func<IGraphicsCaptureItemInterop, IntPtr> criar)
    {
        var fabrica = ActivationFactory.Get("Windows.Graphics.Capture.GraphicsCaptureItem");
        var interop = fabrica.AsInterface<IGraphicsCaptureItemInterop>();
        var ponteiro = criar(interop);
        try { return GraphicsCaptureItem.FromAbi(ponteiro); }
        finally { Marshal.Release(ponteiro); }
    }
}
