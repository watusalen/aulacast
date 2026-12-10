import Foundation

/// As regras do 21 (blackjack) sem rede nem tela: cartas, baralho, valor da mão e pagamento (ADR-013).
/// Banca para em qualquer 17; blackjack paga 3:2; empate devolve a aposta.

public enum Naipe: String, CaseIterable {
    case espadas = "S", copas = "H", ouros = "D", paus = "C"
}

public struct Carta: Equatable {
    /// "A", "2" … "10", "J", "Q", "K".
    public let valor: String
    public let naipe: Naipe

    public init(_ valor: String, _ naipe: Naipe) {
        self.valor = valor
        self.naipe = naipe
    }

    public static let valores = ["A", "2", "3", "4", "5", "6", "7", "8", "9", "10", "J", "Q", "K"]

    /// O ás vale 11 aqui; `valorDaMao` o rebaixa para 1 quando a mão estouraria.
    public var pontos: Int {
        if valor == "A" { return 11 }
        if ["10", "J", "Q", "K"].contains(valor) { return 10 }
        return Int(valor) ?? 0
    }

    /// Formato que vai na rede: valor + naipe ("KS", "10H", "AD").
    public var codigo: String { valor + naipe.rawValue }

    /// Inverso de `codigo` (para os testes). `nil` se o texto não for uma carta.
    public static func de(_ codigo: String) -> Carta? {
        guard codigo.count >= 2, let ultimo = codigo.last, let naipe = Naipe(rawValue: String(ultimo)) else { return nil }
        let valor = String(codigo.dropLast())
        return valores.contains(valor) ? Carta(valor, naipe) : nil
    }
}

/// Os baralhos da mesa (4 embaralhados juntos). Acabando, entra um novo.
public struct Baralho {
    public private(set) var cartas: [Carta]
    private let embaralhar: (inout [Carta]) -> Void

    public init(baralhos: Int = 4, embaralhar: @escaping (inout [Carta]) -> Void = { $0.shuffle() }) {
        self.embaralhar = embaralhar
        var todas: [Carta] = []
        for _ in 0..<baralhos {
            for n in Naipe.allCases { for v in Carta.valores { todas.append(Carta(v, n)) } }
        }
        embaralhar(&todas)
        cartas = todas
    }

    /// Ordem fixa, só para teste: sai primeiro a carta de índice 0.
    public init(ordem: [Carta]) {
        cartas = ordem
        embaralhar = { $0.shuffle() }
    }

    public mutating func comprar() -> Carta {
        if cartas.isEmpty { self = Baralho(embaralhar: embaralhar) }
        return cartas.removeFirst()
    }
}

public struct ValorDaMao: Equatable {
    public let total: Int
    /// Tem um ás contando 11 (o total é "mole": pode pedir sem estourar).
    public let suave: Bool
    public let quantasCartas: Int

    public var estourou: Bool { total > 21 }
    public var blackjack: Bool { quantasCartas == 2 && total == 21 }

    /// "17", ou "7 / 17" quando o ás ainda pode valer 1.
    public var rotulo: String { suave && total < 21 ? "\(total - 10) / \(total)" : "\(total)" }
}

public func valorDaMao(_ cartas: [Carta]) -> ValorDaMao {
    var total = 0, ases = 0
    for c in cartas {
        total += c.pontos
        if c.valor == "A" { ases += 1 }
    }
    while total > 21, ases > 0 { total -= 10; ases -= 1 }
    return ValorDaMao(total: total, suave: ases > 0, quantasCartas: cartas.count)
}

public enum Desfecho: String, Equatable {
    case blackjack, vitoria, empate, derrota, estouro
}

/// O que volta para a carteira de quem apostou `aposta` (a aposta já saiu do saldo ao dar as cartas).
/// Estouro e derrota: 0. Empate: a aposta. Vitória: o dobro. Blackjack contra banca sem blackjack: 2,5 vezes.
public func pagamento(aposta: Int, mao: [Carta], banca: [Carta]) -> (retorno: Int, desfecho: Desfecho) {
    let eu = valorDaMao(mao), dela = valorDaMao(banca)
    if eu.estourou { return (0, .estouro) }
    if eu.blackjack { return dela.blackjack ? (aposta, .empate) : (aposta * 5 / 2, .blackjack) }
    if dela.blackjack { return (0, .derrota) }
    if dela.estourou { return (aposta * 2, .vitoria) }
    if eu.total > dela.total { return (aposta * 2, .vitoria) }
    if eu.total == dela.total { return (aposta, .empate) }
    return (0, .derrota)
}
