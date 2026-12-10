import Foundation
import AulaCastCore

/// Testes CORE da lista de enquetes realizadas (os cards do painel): sobe com cada abertura, acompanha
/// votos e encerramento, e não zera quando as enquetes vão para o CSV.
@MainActor
func testesEnquetesRealizadas(_ assertTest: (Bool, String) -> Void) async {
    print("\n--- [46] Enquetes realizadas (cards) ---")
    let m = EnqueteManagerService()
    assertTest(m.realizadas.isEmpty, "Realizadas: começa vazia")

    _ = m.abrir(pergunta: "Primeira", opcoes: ["A", "B"], multipla: false, anonima: false, id: "p1")
    assertTest(m.realizadas.map(\.id) == ["p1"] && m.realizadas[0].aberta, "Realizadas: a enquete aberta entra na lista")

    _ = m.votar(pessoaId: "x", nome: "Ana", enqueteId: "p1", opcoes: ["o0"])
    assertTest(m.realizadas[0].votantes == 1, "Realizadas: o card acompanha os votos")

    _ = m.abrir(pergunta: "Segunda", opcoes: ["C", "D"], multipla: true, anonima: true, id: "p2")
    assertTest(m.realizadas.map(\.id) == ["p2", "p1"], "Realizadas: a mais nova vem primeiro")
    assertTest(m.realizadas[0].aberta && m.realizadas[1].aberta, "Realizadas: abrir outra não encerra a anterior na lista")
    _ = m.encerrarTodas()

    _ = m.retirarParaSalvar()
    assertTest(m.realizadas.count == 2, "Realizadas: salvar o CSV não esvazia os cards")

    for i in 0..<(EnqueteManagerService.maxRealizadas + 5) {
        _ = m.abrir(pergunta: "Q\(i)", opcoes: ["A", "B"], multipla: false, anonima: false, id: "n\(i)")
        _ = m.encerrarTodas()
    }
    assertTest(m.realizadas.count == EnqueteManagerService.maxRealizadas, "Realizadas: o teto de \(EnqueteManagerService.maxRealizadas) vale")
    assertTest(m.realizadas.first?.id == "n\(EnqueteManagerService.maxRealizadas + 4)", "Realizadas: no teto, saem as mais antigas")

    // MARK: A turma: quem votou e quem não votou
    let l = AttendanceLedger()
    let antes = Date().addingTimeInterval(-1000)
    func entrar(_ id: String, _ nome: String, em t: Date) {
        // Um IP por pessoa: a lista de presença funde quem compartilha o IP.
        l.connected(clientId: id, ip: "10.0.0.\(Array(nome.utf8).reduce(0) { $0 &+ Int($1) } % 250)", at: t)
        l.identified(clientId: id, name: nome, at: t)
    }
    entrar("a", "Ana", em: antes)
    entrar("b", "Bruno", em: antes)
    entrar("c1", "Carla", em: antes)
    entrar("d", "Diego", em: antes)
    l.disconnected(clientId: "d", at: antes.addingTimeInterval(100))   // saiu ANTES da enquete

    let t = EnqueteManagerService()
    _ = t.abrir(pergunta: "Turma", opcoes: ["A", "B"], multipla: false, anonima: false, id: "t1")
    let ana = l.pessoaId(clientId: "a") ?? ""
    _ = t.votar(pessoaId: ana, nome: "Ana", enqueteId: "t1", opcoes: ["o0"])

    // Bruno sai sem votar; Carla cai e volta três vezes (mesma pessoa).
    l.disconnected(clientId: "b")
    for id in ["c1", "c2", "c3"] { l.disconnected(clientId: id); entrar(id == "c1" ? "c2" : (id == "c2" ? "c3" : "c4"), "Carla", em: Date()) }

    let turma = t.atual!.turma(entre: l.todos())
    let faltaram = Set(turma.naoVotaram.compactMap(\.nome))
    assertTest(turma.votaram == 1, "Turma: conta quem votou")
    assertTest(faltaram == ["Bruno", "Carla"], "Turma: quem saiu sem votar continua entre os que não votaram, e quem oscila é uma pessoa só")
    assertTest(!faltaram.contains("Diego"), "Turma: quem saiu antes da enquete abrir não conta")
    assertTest(turma.total == 3, "Turma: o total é votaram + não votaram (3), sem duplicar quem oscila")

    // Quem votou e depois saiu continua contado como votante.
    l.disconnected(clientId: "a")
    assertTest(t.atual!.turma(entre: l.todos()).votaram == 1 && t.atual!.turma(entre: l.todos()).total == 3,
               "Turma: quem votou e saiu continua na conta")
}
