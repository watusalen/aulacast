using Xunit;

// O Despachante é global (a fila da tela do app); um teste troca a fila por uma de verdade.
[assembly: CollectionBehavior(DisableTestParallelization = true)]
