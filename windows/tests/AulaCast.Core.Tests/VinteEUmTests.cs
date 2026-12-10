using AulaCast.Core.Jogo;

namespace AulaCast.Core.Tests;

// Os mesmos casos de src/tests/aulacast-tests/JogoTests.swift (regras do 21), mais o código das cartas.
public class VinteEUmTests
{
    private static Carta[] Mao(params string[] codigos) => codigos.Select(c => Carta.De(c)!.Value).ToArray();

    [Fact] public void AsMaisFiguraEBlackjack() => Assert.True(Regras.ValorDaMao(Mao("AS", "KH")).Blackjack);
    [Fact] public void DoisAsesEUmNoveValem21() => Assert.Equal(21, Regras.ValorDaMao(Mao("AS", "AH", "9D")).Total);
    [Fact] public void VinteECincoEstoura() => Assert.True(Regras.ValorDaMao(Mao("KS", "QH", "5D")).Estourou);
    [Fact] public void MaoSuaveMostraOsDoisTotais() => Assert.Equal("7 / 17", Regras.ValorDaMao(Mao("AS", "6H")).Rotulo);
    [Fact] public void TresCartasSomando21NaoEBlackjack() => Assert.False(Regras.ValorDaMao(Mao("AS", "5H", "KD")).Blackjack);

    [Fact]
    public void BlackjackPagaTresParaDois()
    {
        var (retorno, desfecho) = Regras.Pagamento(100, Mao("AS", "KH"), Mao("9S", "8H"));
        Assert.Equal(250, retorno);
        Assert.Equal(Desfecho.Blackjack, desfecho);
    }

    [Fact] public void BlackjackDosDoisEmpata() => Assert.Equal(Desfecho.Empate, Regras.Pagamento(100, Mao("AS", "KH"), Mao("AD", "QH")).Desfecho);
    [Fact] public void VitoriaDevolveODobro() => Assert.Equal(100, Regras.Pagamento(50, Mao("10S", "9H"), Mao("10D", "7H")).Retorno);
    [Fact] public void EmpateDevolveAAposta() => Assert.Equal(50, Regras.Pagamento(50, Mao("10S", "8H"), Mao("10D", "8H")).Retorno);
    [Fact] public void EstouroPerde() => Assert.Equal(Desfecho.Estouro, Regras.Pagamento(50, Mao("KS", "QH", "5D"), Mao("10D", "7H")).Desfecho);
    [Fact] public void BancaEstourouQuemFicouGanha() => Assert.Equal(100, Regras.Pagamento(50, Mao("10S", "6H"), Mao("10D", "KH", "5H")).Retorno);

    [Fact]
    public void BaralhoAcabandoEntraUmNovo()
    {
        var b = Baralho.ComOrdem(Mao("2S"));
        Assert.Equal("2S", b.Comprar().Codigo);
        b.Comprar();
        Assert.Equal(4 * 52 - 1, b.Cartas.Count);
    }

    [Theory]
    [InlineData("KS")]
    [InlineData("10H")]
    [InlineData("AD")]
    [InlineData("7C")]
    public void CodigoIdaEVolta(string codigo) => Assert.Equal(codigo, Carta.De(codigo)!.Value.Codigo);

    [Theory]
    [InlineData("")]
    [InlineData("K")]
    [InlineData("1S")]
    [InlineData("KX")]
    public void CodigoInvalidoNaoECarta(string codigo) => Assert.Null(Carta.De(codigo));
}
