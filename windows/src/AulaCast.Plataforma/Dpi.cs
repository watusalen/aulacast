namespace AulaCast.Plataforma;

/// Coordenadas em pixels físicos em todos os monitores (molduras, regiões a tapar e miniaturas).
public static class Dpi
{
    public static void PorMonitor() => Nativo.SetProcessDpiAwarenessContext(Nativo.DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2);
}
