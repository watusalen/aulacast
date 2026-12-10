namespace AulaCast.Core;

/// O "DispatchQueue.main" do núcleo: onde o estado da tela é mexido. O app de Windows liga isto à
/// DispatcherQueue da janela; nos testes roda na hora (ou num relógio falso).
public static class Despachante
{
    /// Põe a ação na fila da tela. Padrão: executa na hora (testes, console).
    public static Action<Action> NaTela { get; set; } = a => a();

    /// Executa depois de `segundos`, na fila da tela.
    public static Action<double, Action> Depois { get; set; } = (segundos, acao) =>
        _ = Task.Delay(TimeSpan.FromSeconds(segundos)).ContinueWith(_ => NaTela(acao), TaskScheduler.Default);
}
