using System.Runtime.InteropServices;

namespace AulaCast.Core.Jogo;

// As regras do 21 sem rede nem tela: cartas, baralho, valor da mão e pagamento (ADR-013).
// Banca para em qualquer 17; blackjack paga 3:2; empate devolve a aposta.
// Porte de src/sources/aulacast/models/VinteEUm.swift: o comportamento tem que ser o mesmo.

public enum Naipe { Espadas, Copas, Ouros, Paus }

public static class Naipes
{
    public static readonly IReadOnlyList<Naipe> Todos = [Naipe.Espadas, Naipe.Copas, Naipe.Ouros, Naipe.Paus];

    /// <summary>Letra que vai na rede: S, H, D, C.</summary>
    public static char Codigo(this Naipe naipe) => naipe switch
    {
        Naipe.Espadas => 'S',
        Naipe.Copas => 'H',
        Naipe.Ouros => 'D',
        Naipe.Paus => 'C',
        _ => throw new ArgumentOutOfRangeException(nameof(naipe)),
    };

    public static Naipe? De(char codigo) => codigo switch
    {
        'S' => Naipe.Espadas,
        'H' => Naipe.Copas,
        'D' => Naipe.Ouros,
        'C' => Naipe.Paus,
        _ => null,
    };
}

public readonly record struct Carta(string Valor, Naipe Naipe)
{
    /// <summary>"A", "2" … "10", "J", "Q", "K".</summary>
    public static readonly IReadOnlyList<string> Valores = ["A", "2", "3", "4", "5", "6", "7", "8", "9", "10", "J", "Q", "K"];

    /// <summary>O ás vale 11 aqui; <see cref="Regras.ValorDaMao"/> o rebaixa para 1 quando a mão estouraria.</summary>
    public int Pontos => Valor switch
    {
        "A" => 11,
        "10" or "J" or "Q" or "K" => 10,
        _ => int.TryParse(Valor, out var n) ? n : 0,
    };

    /// <summary>Formato que vai na rede: valor + naipe ("KS", "10H", "AD").</summary>
    public string Codigo => Valor + Naipe.Codigo();

    /// <summary>Inverso de <see cref="Codigo"/>. Nulo se o texto não for uma carta.</summary>
    public static Carta? De(string codigo)
    {
        if (codigo.Length < 2) return null;
        var naipe = Naipes.De(codigo[^1]);
        var valor = codigo[..^1];
        if (naipe is null || !Valores.Contains(valor)) return null;
        return new Carta(valor, naipe.Value);
    }
}

/// <summary>Os baralhos da mesa (4 embaralhados juntos). Acabando, entra um novo de 4.</summary>
public sealed class Baralho
{
    private readonly List<Carta> cartas;
    private readonly Action<List<Carta>> embaralhar;

    public Baralho(int baralhos = 4, Action<List<Carta>>? embaralhar = null)
    {
        this.embaralhar = embaralhar ?? EmbaralharAoAcaso;
        cartas = Montar(baralhos);
        this.embaralhar(cartas);
    }

    private Baralho(IEnumerable<Carta> ordem)
    {
        cartas = [.. ordem];
        embaralhar = EmbaralharAoAcaso;
    }

    /// <summary>Ordem fixa, só para teste: sai primeiro a carta de índice 0.</summary>
    public static Baralho ComOrdem(IEnumerable<Carta> ordem) => new(ordem);

    public IReadOnlyList<Carta> Cartas => cartas;

    public Carta Comprar()
    {
        if (cartas.Count == 0)
        {
            cartas.AddRange(Montar(4));
            embaralhar(cartas);
        }
        var carta = cartas[0];
        cartas.RemoveAt(0);
        return carta;
    }

    private static List<Carta> Montar(int baralhos)
    {
        var todas = new List<Carta>(baralhos * 52);
        for (var i = 0; i < baralhos; i++)
            foreach (var naipe in Naipes.Todos)
                foreach (var valor in Carta.Valores)
                    todas.Add(new Carta(valor, naipe));
        return todas;
    }

    private static void EmbaralharAoAcaso(List<Carta> lista) => Random.Shared.Shuffle(CollectionsMarshal.AsSpan(lista));
}

public readonly record struct ValorDaMao(int Total, bool Suave, int QuantasCartas)
{
    public bool Estourou => Total > 21;
    public bool Blackjack => QuantasCartas == 2 && Total == 21;

    /// <summary>"17", ou "7 / 17" quando o ás ainda pode valer 1.</summary>
    public string Rotulo => Suave && Total < 21 ? $"{Total - 10} / {Total}" : $"{Total}";
}

public enum Desfecho { Blackjack, Vitoria, Empate, Derrota, Estouro }

public static class Regras
{
    public static ValorDaMao ValorDaMao(IReadOnlyList<Carta> cartas)
    {
        int total = 0, ases = 0;
        foreach (var c in cartas)
        {
            total += c.Pontos;
            if (c.Valor == "A") ases++;
        }
        while (total > 21 && ases > 0) { total -= 10; ases--; }
        return new ValorDaMao(total, ases > 0, cartas.Count);
    }

    /// <summary>
    /// O que volta para a carteira de quem apostou (a aposta já saiu do saldo ao dar as cartas).
    /// Estouro e derrota: 0. Empate: a aposta. Vitória: o dobro. Blackjack contra banca sem blackjack: 2,5 vezes.
    /// </summary>
    public static (int Retorno, Desfecho Desfecho) Pagamento(int aposta, IReadOnlyList<Carta> mao, IReadOnlyList<Carta> banca)
    {
        var eu = ValorDaMao(mao);
        var dela = ValorDaMao(banca);
        if (eu.Estourou) return (0, Desfecho.Estouro);
        if (eu.Blackjack) return dela.Blackjack ? (aposta, Desfecho.Empate) : (aposta * 5 / 2, Desfecho.Blackjack);
        if (dela.Blackjack) return (0, Desfecho.Derrota);
        if (dela.Estourou) return (aposta * 2, Desfecho.Vitoria);
        if (eu.Total > dela.Total) return (aposta * 2, Desfecho.Vitoria);
        if (eu.Total == dela.Total) return (aposta, Desfecho.Empate);
        return (0, Desfecho.Derrota);
    }
}
