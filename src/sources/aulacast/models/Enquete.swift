import Foundation

/// Uma alternativa da enquete. O `id` é o que trafega no fio (`o0`, `o1`...), nunca o texto.
public struct OpcaoDaEnquete: Equatable, Identifiable, Sendable {
    public let id: String
    public let texto: String
}

public enum EstadoDaEnquete: String, Sendable {
    case aberta, encerrada
    /// Vocabulário do fio (ADR-011): `open` / `closed`. Os nomes em português ficam só aqui dentro.
    public var fio: String { self == .aberta ? "open" : "closed" }
}

/// A turma de uma enquete: quem votou (só o número) e quem não votou (com perfil, para o anfitrião chamar).
public struct TurmaDaEnquete: Equatable {
    public let votaram: Int
    public let naoVotaram: [AttendanceSummary]
    public var total: Int { votaram + naoVotaram.count }
}

/// Uma enquete (ADR-011): pergunta, 2 a 6 opções, um voto por PESSOA (não por conexão).
/// Só dados e contas; quem aplica as regras é o `EnqueteManagerService` e quem fala com a rede é o ViewModel.
public struct Enquete: Equatable, Identifiable, Sendable {
    public let id: String
    public let pergunta: String
    public let opcoes: [OpcaoDaEnquete]
    public let multipla: Bool
    /// Anônima: o anfitrião não vê quem votou em quê (nem o CSV traz os nomes).
    public let anonima: Bool
    public internal(set) var estado: EstadoDaEnquete = .aberta
    /// Quando foi aberta (horário que aparece no card do painel).
    public internal(set) var abertaEm = Date()
    /// Quando foi encerrada; `nil` enquanto aberta.
    public internal(set) var encerradaEm: Date?
    /// `pessoaId` -> ids das opções escolhidas (nunca vazio).
    public internal(set) var votos: [String: [String]] = [:]
    /// `pessoaId` -> nome na hora do voto, para a lista nominal e o CSV mesmo se a pessoa sair.
    /// Só em enquete NOMINAL: a anônima nem guarda nomes em memória.
    public internal(set) var nomes: [String: String] = [:]
    /// `pessoaId` -> ordem do último voto (maior = mais recente), para decidir quando duas pessoas se fundem.
    var ordem: [String: Int] = [:]

    public var aberta: Bool { estado == .aberta }
    public var votantes: Int { votos.count }
    public var tipo: String { multipla ? "Múltipla escolha" : "Escolha única" }

    /// Votos de cada opção, numa passada: O(V·k), com V votantes e k ≤ 6 opções.
    public var totais: [String: Int] {
        var t = Dictionary(uniqueKeysWithValues: opcoes.map { ($0.id, 0) })
        for escolhidas in votos.values { for o in escolhidas { t[o, default: 0] += 1 } }
        return t
    }

    /// Fatia de quem votou que escolheu a opção, de 0 a 100 (arredondada).
    public func percentual(_ contagem: Int) -> Int {
        votantes == 0 ? 0 : Int((Double(contagem) / Double(votantes) * 100).rounded())
    }

    /// Texto das opções escolhidas por uma pessoa ("A, B"); vazio se ela não votou.
    public func escolha(de pessoaId: String) -> String {
        let ids = Set(votos[pessoaId] ?? [])
        return opcoes.filter { ids.contains($0.id) }.map(\.texto).joined(separator: ", ")
    }
}

// MARK: - Fio (ADR-011): só acréscimos ao protocolo

public extension Enquete {
    /// `POLL_OPENED`: nunca leva voto de ninguém.
    var payloadDeAbertura: [String: Any] {
        ["id": id, "question": pergunta, "options": opcoes.map { ["id": $0.id, "text": $0.texto] },
         "multiple": multipla, "anonymous": anonima]
    }

    /// `POLL_RESULT` / `POLL_CLOSED`: totais da turma e quantos votaram. NUNCA o voto de ninguém:
    /// o navegador guarda o próprio voto (identidade é por nome/IP, sem autenticação; ADR-011).
    var payloadDeResultado: [String: Any] {
        ["id": id, "totals": totais, "voters": votantes]
    }

    /// O que vai no `CONNECTED` de quem entra ou reconecta. Aberta, sem totais (quem ainda não
    /// votou não os vê); encerrada, com totais (todos veem).
    var snapshotParaConexao: [String: Any] {
        var s = payloadDeAbertura
        s["state"] = estado.fio
        if !aberta { s["totals"] = totais; s["voters"] = votantes }
        return s
    }
}

/// O que o anfitrião já digitou no formulário. Vive no ViewModel: trocar de aba não perde o rascunho.
public struct RascunhoDaEnquete: Equatable {
    /// Campo de opção com identidade própria: remover uma do meio não embaralha as outras.
    public struct Campo: Identifiable, Equatable {
        public let id = UUID()
        public var texto = ""
        public init() {}
    }
    public var pergunta = ""
    public var campos = [Campo(), Campo()]
    public var multipla = false
    public var anonima = false
    public init() {}
}

extension Enquete {
    /// Quem fazia parte da turma enquanto a enquete esteve aberta: quem já votou e toda pessoa com nome que
    /// teve alguma conexão entre a abertura e o encerramento (ou agora, se ainda aberta). Conta por PESSOA,
    /// não por conexão: quem cai e volta várias vezes é um só, e quem saiu sem votar continua entre os que
    /// não votaram. O(P · C): P pessoas, C conexões de cada uma.
    public func turma(entre resumos: [AttendanceSummary], agora: Date = Date()) -> TurmaDaEnquete {
        let fim = encerradaEm ?? agora
        let naoVotaram = resumos.filter { r in
            votos[r.pessoaId] == nil
                && r.conexoes.contains { $0.entrouAs <= fim && ($0.saiuAs ?? .distantFuture) >= abertaEm }
        }
        return TurmaDaEnquete(votaram: votantes, naoVotaram: naoVotaram)
    }
}
