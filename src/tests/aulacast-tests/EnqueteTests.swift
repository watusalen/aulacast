import Foundation
import Network
import AulaCastCore

/// Recebe os votos que o servidor deixa passar (o que chega ao ViewModel).
private final class ColetorDeVotos: PollObserverProtocol {
    private(set) var votos: [(clientId: String, pollId: String, options: [String])] = []
    func didReceivePollVote(clientId: String, pollId: String, options: [String]) { votos.append((clientId, pollId, options)) }
}

/// Testes CORE das enquetes (ADR-011, RF-22): regras, privacidade, reconexão, fim da transmissão, CSV e avisos.
@MainActor
func testesEnquete(
    _ assertTest: (Bool, String) -> Void,
    _ montarVM: (Bool, Bool) -> (MainViewModel, FakeCaptureService, FakeServer)
) async {
    print("\n--- [45] Enquetes ---")
    func esperar() async { try? await Task.sleep(nanoseconds: 300_000_000) }
    let ops = ["Swift", "JS", "C"]

    // MARK: Abrir: validação
    do {
        let m = EnqueteManagerService()
        func erro(_ p: String, _ o: [String]) -> ErroDaEnquete? {
            if case .failure(let e) = m.abrir(pergunta: p, opcoes: o, multipla: false, anonima: false) { return e }
            return nil
        }
        assertTest(erro("   ", ops) == .semPergunta, "Enquete: pergunta vazia é recusada")
        assertTest(erro("Q", ["Só uma"]) == .poucasOpcoes && erro("Q", ["A", "  ", ""]) == .poucasOpcoes, "Enquete: menos de 2 opções (vazias não contam) é recusada")
        assertTest(erro("Q", (1...7).map { "o\($0)" }) == .muitasOpcoes, "Enquete: mais de 6 opções é recusada")
        assertTest(erro(String(repeating: "x", count: 141), ops) == .perguntaLonga, "Enquete: pergunta com mais de 140 caracteres é recusada")
        assertTest(erro("Q", ["A", String(repeating: "y", count: 61)]) == .opcaoLonga, "Enquete: opção com mais de 60 caracteres é recusada")
        assertTest(erro("Q", ["Sim", " sim "]) == .opcoesRepetidas, "Enquete: opções repetidas (sem diferenciar caixa) são recusadas")
        assertTest(m.atual == nil && m.historico.isEmpty, "Enquete: recusada não deixa rastro")
        let limite = (1...6).map { String(repeating: Character(UnicodeScalar(96 + $0)!), count: 60) }
        if case .success(let r) = m.abrir(pergunta: String(repeating: "x", count: 140), opcoes: limite, multipla: false, anonima: false) {
            assertTest(r.pergunta.count == 140 && r.opcoes.count == 6, "Enquete: limites exatos (140, 6 opções de 60) passam")
            assertTest(r.percentual(0) == 0 && r.votantes == 0, "Enquete: sem votos o percentual é 0")
        } else { assertTest(false, "Enquete: limites exatos (140, 6 opções de 60) passam") }
    }
    do {
        let m = EnqueteManagerService()
        if case .success(let r) = m.abrir(pergunta: "  Qual?  ", opcoes: [" A ", "", "B"], multipla: false, anonima: false) {
            assertTest(r.pergunta == "Qual?" && r.opcoes.map(\.texto) == ["A", "B"] && r.opcoes.map(\.id) == ["o0", "o1"], "Enquete: textos aparados, vazias descartadas, ids o0, o1")
        } else { assertTest(false, "Enquete: textos aparados") }

        // Várias ao mesmo tempo: abrir outra NÃO encerra a anterior.
        let primeira = m.atual!
        guard case .success(let segunda) = m.abrir(pergunta: "Outra?", opcoes: ops, multipla: true, anonima: true) else { return }
        assertTest(m.abertas.count == 2 && m.abertas.allSatisfy { $0.estado == .aberta } && m.abertas.first?.pergunta == "Outra?", "Enquete: abrir outra não encerra a anterior")
        assertTest(m.atual?.pergunta == "Outra?" && m.historico.count == 2 && m.historico.allSatisfy { $0.estado == .aberta }, "Enquete: as duas ficam abertas e no histórico")
        let votoNaPrimeira = m.votar(pessoaId: "p", nome: "Ana", enqueteId: primeira.id, opcoes: ["o0"])
        assertTest((try? votoNaPrimeira.get())?.votantes == 1 && m.abertas.first(where: { $0.id == segunda.id })?.votantes == 0, "Voto: cada enquete tem os próprios votos")
        assertTest(m.votar(pessoaId: "p", nome: "Ana", enqueteId: "id-inexistente", opcoes: ["o0"]) == .failure(.enqueteDiferente), "Voto: enquete desconhecida (id) é recusada")
        assertTest(m.encerrar(id: primeira.id)?.estado == .encerrada && m.abertas.count == 1 && m.abertas.first?.id == segunda.id, "Enquete: encerrar uma deixa a outra aberta")
        assertTest(m.votar(pessoaId: "q", nome: "Bia", enqueteId: primeira.id, opcoes: ["o0"]) == .failure(.semEnqueteAberta), "Voto: enquete encerrada não aceita voto")
        let _ = m.encerrar(id: primeira.id)
        // Teto de abertas ao mesmo tempo.
        let t = EnqueteManagerService()
        for i in 1...EnqueteManagerService.maxAbertas { _ = t.abrir(pergunta: "Q\(i)", opcoes: ops, multipla: false, anonima: false) }
        if case .failure(let e) = t.abrir(pergunta: "Extra", opcoes: ops, multipla: false, anonima: false) {
            assertTest(e == .muitasAbertas, "Enquete: o limite de abertas ao mesmo tempo é recusado")
        } else { assertTest(false, "Enquete: o limite de abertas ao mesmo tempo é recusado") }
        assertTest(t.paraConexao.count == EnqueteManagerService.maxAbertas, "Fio: o CONNECTED leva todas as abertas")

        // Regras de voto: múltipla escolha (1...N), ids da própria enquete, sem repetição.
        let id = segunda.id
        func voto(_ pessoa: String, _ ids: [String]) -> Result<Enquete, VotoRecusado> { m.votar(pessoaId: pessoa, nome: pessoa, enqueteId: id, opcoes: ids) }
        assertTest(voto("a", []) == .failure(.quantidadeInvalida), "Voto: vazio é recusado")
        assertTest(voto("a", ["o9"]) == .failure(.opcaoInvalida), "Voto: opção que não é da enquete é recusada")
        assertTest(voto("a", ["o0", "o0"]) == .failure(.quantidadeInvalida), "Voto: opção repetida é recusada")
        assertTest((try? voto("a", ["o0", "o2"]).get())?.votantes == 1, "Voto: múltipla aceita 2 opções")
        assertTest((try? voto("b", ["o0", "o1", "o2"]).get())?.votantes == 2, "Voto: múltipla aceita todas as N opções")
        assertTest(m.atual?.votos["a"] == ["o0", "o2"], "Voto: a pessoa fica com o que escolheu")

        // Trocar o voto substitui (não soma) e conta uma pessoa só.
        let trocado = try? voto("a", ["o1"]).get()
        assertTest(trocado?.votantes == 2 && trocado?.totais == ["o0": 1, "o1": 2, "o2": 1], "Voto: trocar substitui o anterior, sem duplicar a pessoa")

        // Percentuais: sobre quem votou.
        _ = voto("c", ["o0"])
        let e = m.atual!
        assertTest(e.votantes == 3 && e.percentual(e.totais["o0"] ?? 0) == 67 && e.percentual(e.totais["o2"] ?? 0) == 33, "Enquete: percentual é a fatia de quem votou (2 de 3 = 67%, 1 de 3 = 33%)")

        m.encerrarTodas()
        assertTest(voto("d", ["o0"]) == .failure(.semEnqueteAberta), "Voto: enquete encerrada não aceita voto")
        assertTest(m.atual?.votantes == 3, "Enquete: encerrar mantém o resultado")
    }
    do {
        let m = EnqueteManagerService()
        guard case .success(let r) = m.abrir(pergunta: "Q", opcoes: ops, multipla: false, anonima: false) else { return }
        assertTest(m.votar(pessoaId: "a", nome: "Ana", enqueteId: r.id, opcoes: ["o0", "o1"]) == .failure(.quantidadeInvalida), "Voto: escolha única com 2 opções é recusada")
        assertTest((try? m.votar(pessoaId: "a", nome: "Ana", enqueteId: r.id, opcoes: ["o1"]).get()) != nil, "Voto: escolha única aceita 1")

        // O que vai ao fio: abertura sem voto; retrato aberto sem totais; encerrado com totais; nunca o voto de ninguém.
        let e = m.atual!
        assertTest(e.payloadDeAbertura["votes"] == nil && e.payloadDeAbertura["totals"] == nil, "Fio: POLL_OPENED não leva totais nem votos")
        assertTest(e.snapshotParaConexao["totals"] == nil && e.snapshotParaConexao["state"] as? String == "open", "Fio: retrato da enquete aberta não leva totais")
        assertTest(e.payloadDeResultado["mine"] == nil && e.snapshotParaConexao["mine"] == nil && e.payloadDeAbertura["mine"] == nil, "Fio: o servidor nunca manda o voto de ninguém (`mine` não existe)")
        m.encerrarTodas()
        assertTest((m.atual!.snapshotParaConexao["totals"] as? [String: Int])?["o1"] == 1, "Fio: retrato da encerrada traz os totais")
        let entregues = m.retirarParaSalvar()
        assertTest(entregues.count == 1 && m.historico.isEmpty && m.atual != nil, "Enquete: entregar para o CSV zera o histórico e mantém a última no painel")
    }

    // MARK: CSV
    do {
        let m = EnqueteManagerService()
        guard case .success(let a) = m.abrir(pergunta: "=Cuidado; \"aspas\"", opcoes: ["Sim", "Não"], multipla: false, anonima: false) else { return }
        for (p, n, o) in [("1", "Bia", "o0"), ("2", "ana", "o0"), ("3", "Caio", "o1"), ("4", "Davi", "o0"), ("5", "Eva", "o1")] {
            _ = m.votar(pessoaId: p, nome: n, enqueteId: a.id, opcoes: [o])
        }
        guard case .success(let b) = m.abrir(pergunta: "Anônima?", opcoes: ["X", "Y"], multipla: true, anonima: true) else { return }
        _ = m.votar(pessoaId: "1", nome: "Segredo", enqueteId: b.id, opcoes: ["o0", "o1"])
        m.encerrarTodas()
        let dados = EnqueteCSV.gerar(enquetes: m.historico)
        let texto = String(decoding: dados, as: UTF8.self)
        let linhas = texto.components(separatedBy: "\r\n")
        assertTest(Array(dados.prefix(3)) == [0xEF, 0xBB, 0xBF], "CSV de enquetes: UTF-8 com BOM")
        assertTest(linhas[0] == "\u{FEFF}Enquete;Tipo;Votos anônimos;Opção;Votos;Percentual;Quem votou", "CSV de enquetes: cabeçalho exato")
        assertTest(linhas.count == 6 && linhas.last == "", "CSV de enquetes: uma linha por opção, linhas em CRLF")
        assertTest(linhas[1] == "\"'=Cuidado; \"\"aspas\"\"\";Escolha única;Não;Sim;3;60%;ana / Bia / Davi",
                   "CSV de enquetes: nominal lista os nomes (ordem alfabética, ' / '), 60% e pergunta neutralizada")
        assertTest(linhas[2].hasSuffix(";Não;2;40%;Caio / Eva"), "CSV de enquetes: segunda opção com 40%")
        assertTest(linhas[3] == "Anônima?;Múltipla escolha;Sim;X;1;100%;" && linhas[4] == "Anônima?;Múltipla escolha;Sim;Y;1;100%;", "CSV de enquetes: anônima traz 'Sim' e 'Quem votou' vazio")
        assertTest(!texto.contains("Segredo"), "CSV de enquetes: anônima nunca traz o nome de quem votou")

        // Nome de arquivo e unicidade.
        let pasta = FileManager.default.temporaryDirectory.appendingPathComponent("enquetes-\(UUID().uuidString)")
        defer { try? FileManager.default.removeItem(at: pasta) }
        let fim = Date(timeIntervalSince1970: 1_772_460_000)
        let utc = TimeZone(identifier: "UTC")!
        let r1 = EnqueteWriter.salvar(enquetes: m.historico, fimDaSessao: fim, pasta: pasta, fuso: utc)
        let r2 = EnqueteWriter.salvar(enquetes: m.historico, fimDaSessao: fim, pasta: pasta, fuso: utc)
        if case .salvas(let u1, let n) = r1, case .salvas(let u2, _) = r2 {
            assertTest(u1.lastPathComponent.hasPrefix("enquetes-2026-") && u1.pathExtension == "csv" && n == 2, "CSV de enquetes: arquivo enquetes-AAAA-MM-DD-HHmm.csv")
            assertTest(u1 != u2 && u2.lastPathComponent.hasSuffix("-2.csv"), "CSV de enquetes: nome repetido ganha -2, sem sobrescrever")
        } else { assertTest(false, "CSV de enquetes: gravação em disco") }
        assertTest(EnqueteWriter.salvar(enquetes: [], fimDaSessao: fim, pasta: pasta) == .vazia, "CSV de enquetes: sem enquetes não grava")
        assertTest(PastasDoApp.enquetes.lastPathComponent == "Enquetes", "Pasta das enquetes: Documents/AulaCast/Enquetes")
    }

    // MARK: Servidor: formato, identificação, limite de frequência, JSON torto
    do {
        let h = WebSocketHandlerService()
        let coletor = ColetorDeVotos()
        h.pollObserver = coletor
        let conexao = NWConnection(host: "127.0.0.1", port: 9, using: .tcp) // nunca iniciada
        func enviar(_ json: String, _ id: String = "w1") { h.processClientJSON(json, clientId: id, fallbackName: "x", connection: conexao) }
        let voto = "{\"type\":\"POLL_VOTE\",\"payload\":{\"id\":\"p1\",\"options\":[\"o0\"]}}"

        enviar(voto)
        assertTest(coletor.votos.isEmpty, "Servidor: POLL_VOTE sem IDENTIFY é ignorado")
        enviar("{\"type\":\"IDENTIFY\",\"payload\":{\"name\":\"Ana\"}}")
        for torto in ["{\"type\":\"POLL_VOTE\"}", "{\"type\":\"POLL_VOTE\",\"payload\":{\"id\":1,\"options\":[\"o0\"]}}",
                      "{\"type\":\"POLL_VOTE\",\"payload\":{\"id\":\"p1\",\"options\":\"o0\"}}",
                      "{\"type\":\"POLL_VOTE\",\"payload\":{\"id\":\"p1\",\"options\":[1,2]}}",
                      "{\"type\":\"POLL_VOTE\",\"payload\":{\"id\":\"p1\",\"options\":[]}}",
                      "{\"type\":\"POLL_VOTE\",\"payload\":{\"id\":\"p1\",\"options\":[\"a\",\"b\",\"c\",\"d\",\"e\",\"f\",\"g\"]}}",
                      "{\"type\":\"POLL_VOTE\",\"payload\":{\"id\":\"\(String(repeating: "i", count: 65))\",\"options\":[\"o0\"]}}",
                      "{\"type\":\"POLL_VOTE\",\"payload\":{\"id\":\"p1\",\"options\":[\"\(String(repeating: "o", count: 65))\"]}}",
                      "{isto não é json", "{\"type\":\"POLL_VOTE\",\"payload\":[1,2]}"] {
            enviar(torto)
        }
        assertTest(coletor.votos.isEmpty, "Servidor: payload malformado, grande ou de tipo errado é ignorado, sem travar")
        enviar(voto)
        assertTest(coletor.votos.count == 1 && coletor.votos[0].options == ["o0"] && coletor.votos[0].clientId == "w1", "Servidor: voto bem formado de quem se identificou passa")
        let agora = Date()
        let h2 = WebSocketHandlerService()
        let passou = (0..<12).filter { h2.permitirVoto(clientId: "a", agora: agora.addingTimeInterval(Double($0) * 0.1)) }.count
        assertTest(passou == 10, "Servidor: no máximo 10 votos a cada 10 s por conexão")
        assertTest(h2.permitirVoto(clientId: "a", agora: agora.addingTimeInterval(11)), "Servidor: passada a janela, volta a aceitar")
        // O limite é por IP: conexões diferentes do mesmo IP dividem a conta, e reconectar não a zera.
        let h3 = WebSocketHandlerService()
        let porIP = (0..<12).filter { h3.permitirVoto(ip: "10.0.0.1", agora: agora.addingTimeInterval(Double($0) * 0.1)) }.count
        assertTest(porIP == 10 && !h3.permitirVoto(ip: "10.0.0.1", agora: agora.addingTimeInterval(2)), "Servidor: o limite de votos vale por IP (reconectar não zera)")
        assertTest(h3.permitirVoto(ip: "10.0.0.2", agora: agora), "Servidor: outro IP tem a sua própria conta")
        assertTest(h3.permitirVoto(ip: "10.0.0.1", agora: agora.addingTimeInterval(11)), "Servidor: passada a janela, o IP volta a votar")

        h.anunciarEnquete(["id": "p1", "state": "open"])
        assertTest((h.payloadDeBoasVindas()["poll"] as? [String: Any])?["id"] as? String == "p1", "Servidor: o CONNECTED traz a enquete atual")
        h.reset()
        assertTest(h.payloadDeBoasVindas()["poll"] == nil, "Servidor religado não herda a enquete")
    }

    // MARK: ViewModel: identidade, privacidade, reconexão, ciclo de vida
    func preparar(_ vm: MainViewModel) -> URL {
        let pasta = FileManager.default.temporaryDirectory.appendingPathComponent("enq-vm-\(UUID().uuidString)")
        vm.pastaDasEnquetes = pasta.appendingPathComponent("enquetes")
        vm.pastaDasChamadas = pasta.appendingPathComponent("chamadas")
        return pasta
    }
    func entrar(_ vm: MainViewModel, _ id: String, _ ip: String, _ nome: String?) {
        vm.didClientConnect(ConnectedClient(id: id, name: "Conexão", ipAddress: ip))
        if let nome { vm.didIdentifyStudent(clientId: id, name: nome) }
    }
    do {
        let (vm, _, servidor) = montarVM(true, false)
        let pasta = preparar(vm)
        defer { try? FileManager.default.removeItem(at: pasta) }
        var agendados: [() -> Void] = []
        vm.espacadorDeResultados.agendar = { _, f in agendados.append(f) }
        vm.abrirSala()
        assertTest(servidor.retratoDaEnquete == nil, "Enquete: sem enquete o retrato do servidor está vazio")
        entrar(vm, "a1", "10.0.0.1", "Ana")
        entrar(vm, "a2", "10.0.0.1", "Ana")      // a mesma pessoa em outro navegador
        entrar(vm, "b1", "10.0.0.2", "Bia")
        entrar(vm, "x1", "10.0.0.3", nil)        // ainda sem nome
        await esperar()
        assertTest(vm.abrirEnquete(pergunta: "Qual?", opcoes: ops, multipla: false, anonima: false) == nil, "Enquete: o anfitrião abre na sala de espera")
        let idDaEnquete = vm.enquetes.atual?.id ?? ""
        assertTest(servidor.mensagensDeEnquete.last?.type == "POLL_OPENED" && servidor.mensagensDeEnquete.last?.clientId == nil, "Enquete: POLL_OPENED vai a todos")
        assertTest(servidor.retratoDaEnquete?["id"] as? String == idDaEnquete, "Enquete: o retrato do CONNECTED é atualizado")
        servidor.mensagensDeEnquete.removeAll()

        vm.didReceivePollVote(clientId: "x1", pollId: idDaEnquete, options: ["o0"])
        await esperar()
        assertTest(vm.enquetes.atual?.votantes == 0, "Voto: quem não se identificou não vota")

        vm.didReceivePollVote(clientId: "a1", pollId: idDaEnquete, options: ["o0"])
        await esperar()
        let resultados = servidor.mensagensDeEnquete.filter { $0.type == "POLL_RESULT" }
        assertTest(Set(resultados.compactMap(\.clientId)) == ["a1", "a2"], "Privacidade: o resultado vai só às conexões de quem votou (a pessoa, nos dois navegadores)")
        assertTest(resultados.allSatisfy { $0.payload["mine"] == nil && $0.payload["voters"] as? Int == 1 }, "Fio: POLL_RESULT leva só os totais e quantos votaram, nunca o voto")
        assertTest(!servidor.mensagensDeEnquete.contains { $0.clientId == "b1" || $0.clientId == "x1" }, "Privacidade: quem não votou não recebe totais")

        // A mesma pessoa no segundo navegador: troca o voto, continua um voto só.
        vm.didReceivePollVote(clientId: "a2", pollId: idDaEnquete, options: ["o2"])
        await esperar()
        assertTest(vm.enquetes.atual?.votantes == 1 && vm.enquetes.atual?.votos.values.first == ["o2"], "Voto: a mesma pessoa em duas conexões conta uma vez e o último voto vale")

        // Reconexão: o servidor não devolve voto nenhum; o navegador reenvia o seu e a pessoa continua com um voto só.
        servidor.mensagensDeEnquete.removeAll()
        entrar(vm, "a3", "10.0.0.1", "Ana")
        await esperar()
        assertTest(!servidor.mensagensDeEnquete.contains { $0.clientId == "a3" }, "Reconexão: o servidor não devolve o voto nem totais por conta própria")
        vm.didReceivePollVote(clientId: "a3", pollId: idDaEnquete, options: ["o2"])
        await esperar()
        assertTest(servidor.mensagensDeEnquete.contains { $0.clientId == "a3" && $0.type == "POLL_RESULT" }, "Reconexão: o voto reenviado pelo navegador traz os totais de volta")
        entrar(vm, "b2", "10.0.0.2", "Bia")      // Bia não votou: nada de totais
        await esperar()
        assertTest(!servidor.mensagensDeEnquete.contains { $0.clientId == "b2" }, "Reconexão: quem não votou não recebe totais")
        assertTest(vm.enquetes.atual?.votantes == 1, "Reconexão: não duplica voto")

        // Voto defasado: enquete diferente devolve a abertura certa.
        servidor.mensagensDeEnquete.removeAll()
        vm.didReceivePollVote(clientId: "b1", pollId: "id-antigo", options: ["o0"])
        await esperar()
        assertTest(servidor.mensagensDeEnquete.last?.type == "POLL_OPENED" && servidor.mensagensDeEnquete.last?.clientId == "b1", "Voto defasado: a conexão recebe a enquete atual")

        // Abrir outra NÃO encerra a anterior: as duas seguem abertas e ninguém recebe POLL_CLOSED.
        servidor.mensagensDeEnquete.removeAll()
        let idAnterior = vm.enquetes.atual?.id ?? ""
        _ = vm.abrirEnquete(pergunta: "Outra?", opcoes: ["A", "B"], multipla: true, anonima: true)
        assertTest(vm.recadoDaEnquete == nil && vm.enquetes.abertas.count == 2, "Enquete: abrir outra não encerra a anterior")
        assertTest(servidor.mensagensDeEnquete.map(\.type) == ["POLL_OPENED"], "Enquete: só a abertura da nova vai para a turma")
        // Encerrar a anterior pelo id: todos recebem o resultado dela e a nova continua aberta.
        servidor.mensagensDeEnquete.removeAll()
        vm.encerrarEnquete(id: idAnterior)
        let tipos = servidor.mensagensDeEnquete.map(\.type)
        assertTest(tipos.filter { $0 == "POLL_CLOSED" }.count == 5 && vm.enquetes.abertas.count == 1 && vm.enquetes.abertas.first?.pergunta == "Outra?", "Enquete: encerrar uma entrega o resultado dela a todos e deixa a outra aberta")
        let fechadaDaAna = servidor.mensagensDeEnquete.first { $0.type == "POLL_CLOSED" && $0.clientId == "a1" }
        let fechadaDaBia = servidor.mensagensDeEnquete.first { $0.type == "POLL_CLOSED" && $0.clientId == "b1" }
        assertTest(fechadaDaAna?.payload["mine"] == nil && fechadaDaBia?.payload["mine"] == nil && fechadaDaBia?.payload["voters"] as? Int == 1, "Encerrada: todos recebem o mesmo resultado, sem voto individual")
    }
    do {
        // Fim da transmissão: encerra a enquete, grava o CSV depois e enfileira os avisos.
        let (vm, _, servidor) = montarVM(true, false)
        let pasta = preparar(vm)
        defer { try? FileManager.default.removeItem(at: pasta) }
        vm.abrirSala()
        entrar(vm, "a1", "10.0.0.1", "Ana")
        await esperar()
        vm.startStream()
        await esperar()
        _ = vm.abrirEnquete(pergunta: "Durante?", opcoes: ops, multipla: false, anonima: false)
        vm.didReceivePollVote(clientId: "a1", pollId: vm.enquetes.atual?.id ?? "", options: ["o1"])
        await esperar()
        vm.togglePause()
        vm.togglePause()
        assertTest(vm.enquetes.temEnqueteAberta && !servidor.mensagensDeEnquete.contains { $0.type == "POLL_CLOSED" }, "Enquete: pausar a transmissão não mexe nela")

        vm.stopStream()
        await esperar()
        assertTest(!vm.enquetes.temEnqueteAberta && servidor.mensagensDeEnquete.contains { $0.type == "POLL_CLOSED" }, "Enquete: parar a transmissão a encerra")
        assertTest(vm.enquetes.historico.isEmpty && vm.enquetes.atual?.votantes == 1, "Enquete: o histórico foi para o CSV e o resultado continua no painel")
        let arquivos = (try? FileManager.default.contentsOfDirectory(at: vm.pastaDasEnquetes, includingPropertiesForKeys: nil)) ?? []
        assertTest(arquivos.count == 1 && arquivos[0].lastPathComponent.hasPrefix("enquetes-"), "Enquete: o CSV é gravado ao parar")
        let csv = arquivos.first.flatMap { try? String(contentsOf: $0, encoding: .utf8) } ?? ""
        assertTest(csv.contains("Durante?;Escolha única;Não;JS;1;100%;Ana"), "Enquete: o CSV nominal traz quem votou")
        assertTest(vm.avisoDaChamada?.texto == "Lista dos participantes salva", "Avisos: a lista de presença aparece primeiro")
        vm.avisoDaChamada = nil
        assertTest(vm.avisoDaChamada?.texto == "Enquetes salvas (1)" && vm.avisoDaChamada?.arquivo?.lastPathComponent == arquivos.first?.lastPathComponent, "Avisos: as enquetes salvas aparecem em seguida, sem sobrescrever")
        vm.avisoDaChamada = nil
        assertTest(vm.avisoDaChamada == nil, "Avisos: a fila acaba")
    }
    do {
        // A captura cai sozinha: a enquete também encerra e o CSV é gravado.
        let (vm, _, _) = montarVM(true, false)
        let pasta = preparar(vm)
        defer { try? FileManager.default.removeItem(at: pasta) }
        vm.abrirSala()
        vm.startStream()
        await esperar()
        _ = vm.abrirEnquete(pergunta: "Cai?", opcoes: ops, multipla: false, anonima: true)
        vm.captureDidStopUnexpectedly(reason: "O monitor foi desconectado.")
        await esperar()
        assertTest(!vm.enquetes.temEnqueteAberta, "Enquete: a captura que cai a encerra")
        assertTest(((try? FileManager.default.contentsOfDirectory(atPath: vm.pastaDasEnquetes.path)) ?? []).count == 1, "Enquete: o CSV também sai quando a captura cai")
        assertTest(vm.avisoDaChamada?.texto == "Enquetes salvas (1)", "Avisos: sem lista de presença, só as enquetes")
        vm.stopStream()
        await esperar()
    }
    do {
        // Sem enquete nenhuma, nada é gravado nem avisado por elas.
        let (vm, _, _) = montarVM(true, false)
        let pasta = preparar(vm)
        defer { try? FileManager.default.removeItem(at: pasta) }
        vm.abrirSala()
        vm.startStream()
        await esperar()
        vm.stopStream()
        await esperar()
        assertTest(!FileManager.default.fileExists(atPath: vm.pastaDasEnquetes.path) && vm.avisoDaChamada == nil, "Enquete: sem enquetes não há CSV nem aviso")
    }
    // MARK: Contrato do fio (os MESMOS literais estão em poll-panel.test.js e main-messages.test.js)
    do {
        func objeto(_ o: Any) -> NSDictionary { ((try? JSONSerialization.data(withJSONObject: o)).flatMap { try? JSONSerialization.jsonObject(with: $0) }) as? NSDictionary ?? [:] }
        func literal(_ t: String) -> NSDictionary { (try? JSONSerialization.jsonObject(with: Data(t.utf8))) as? NSDictionary ?? [:] }
        let connectedAberta = "{\"id\":\"p1\",\"question\":\"Qual?\",\"options\":[{\"id\":\"o0\",\"text\":\"Swift\"},{\"id\":\"o1\",\"text\":\"JS\"}],\"multiple\":false,\"anonymous\":true,\"state\":\"open\"}"
        let connectedEncerrada = "{\"id\":\"p1\",\"question\":\"Qual?\",\"options\":[{\"id\":\"o0\",\"text\":\"Swift\"},{\"id\":\"o1\",\"text\":\"JS\"}],\"multiple\":false,\"anonymous\":true,\"state\":\"closed\",\"totals\":{\"o0\":0,\"o1\":1},\"voters\":1}"
        let pollOpened = "{\"type\":\"POLL_OPENED\",\"payload\":{\"id\":\"p1\",\"question\":\"Qual?\",\"options\":[{\"id\":\"o0\",\"text\":\"Swift\"},{\"id\":\"o1\",\"text\":\"JS\"}],\"multiple\":false,\"anonymous\":true}}"
        let pollResult = "{\"type\":\"POLL_RESULT\",\"payload\":{\"id\":\"p1\",\"totals\":{\"o0\":0,\"o1\":1},\"voters\":1}}"
        let pollClosed = "{\"type\":\"POLL_CLOSED\",\"payload\":{\"id\":\"p1\",\"totals\":{\"o0\":0,\"o1\":1},\"voters\":1}}"
        let pollVote = "{\"type\":\"POLL_VOTE\",\"payload\":{\"id\":\"p1\",\"options\":[\"o1\"]}}"

        let m = EnqueteManagerService()
        guard case .success(let r) = m.abrir(pergunta: "Qual?", opcoes: ["Swift", "JS"], multipla: false, anonima: true, id: "p1") else { return }
        assertTest(objeto(r.snapshotParaConexao) == literal(connectedAberta), "Contrato: CONNECTED.poll aberto (state \"open\")")
        assertTest(objeto(["type": "POLL_OPENED", "payload": r.payloadDeAbertura]) == literal(pollOpened), "Contrato: POLL_OPENED")
        _ = m.votar(pessoaId: "a", nome: "Ana", enqueteId: "p1", opcoes: ["o1"])
        assertTest(objeto(["type": "POLL_RESULT", "payload": m.atual!.payloadDeResultado]) == literal(pollResult), "Contrato: POLL_RESULT (sem `mine`)")
        m.encerrarTodas()
        assertTest(objeto(["type": "POLL_CLOSED", "payload": m.atual!.payloadDeResultado]) == literal(pollClosed), "Contrato: POLL_CLOSED (sem `mine`)")
        assertTest(objeto(m.atual!.snapshotParaConexao) == literal(connectedEncerrada), "Contrato: CONNECTED.poll encerrado (state \"closed\", com totais)")
        assertTest(m.atual!.anonima && m.atual!.nomes.isEmpty, "Privacidade: enquete anônima nem guarda o nome de quem votou")
        let nominal = EnqueteManagerService()
        _ = nominal.abrir(pergunta: "Q", opcoes: ops, multipla: false, anonima: false, id: "n1")
        _ = nominal.votar(pessoaId: "a", nome: "Ana", enqueteId: "n1", opcoes: ["o0"])
        assertTest(nominal.atual?.nomes == ["a": "Ana"], "Privacidade: enquete nominal guarda o nome (lista e CSV)")

        // O POLL_VOTE do contrato é aceito pelo servidor real e chega ao ViewModel com o formato certo.
        let h = WebSocketHandlerService()
        let coletor = ColetorDeVotos()
        h.pollObserver = coletor
        let conexao = NWConnection(host: "127.0.0.1", port: 9, using: .tcp)
        h.processClientJSON("{\"type\":\"IDENTIFY\",\"payload\":{\"name\":\"Ana\"}}", clientId: "w1", fallbackName: "x", connection: conexao)
        h.processClientJSON(pollVote, clientId: "w1", fallbackName: "x", connection: conexao)
        assertTest(coletor.votos.count == 1 && coletor.votos[0].pollId == "p1" && coletor.votos[0].options == ["o1"], "Contrato: o POLL_VOTE do navegador é aceito pelo servidor")
        h.anunciarEnquete(m.atual!.snapshotParaConexao)
        assertTest(objeto(h.payloadDeBoasVindas()["poll"] as Any) == literal(connectedEncerrada), "Contrato: o CONNECTED real traz o mesmo retrato")
    }

    // MARK: Fusão na lista de presença: o voto não fica órfão
    do {
        let ledger = AttendanceLedger()
        let m = EnqueteManagerService(resolverId: ledger.idAtual)
        ledger.connected(clientId: "c1", ip: "10.0.0.1"); ledger.identified(clientId: "c1", name: "Ana")
        ledger.connected(clientId: "c2", ip: "10.0.0.2"); ledger.identified(clientId: "c2", name: "Xis")
        let ana = ledger.pessoaId(clientId: "c1") ?? "", xis = ledger.pessoaId(clientId: "c2") ?? ""
        guard case .success(let r) = m.abrir(pergunta: "Q", opcoes: ops, multipla: false, anonima: false) else { return }
        _ = m.votar(pessoaId: ana, nome: "Ana", enqueteId: r.id, opcoes: ["o0"])
        _ = m.votar(pessoaId: xis, nome: "Xis", enqueteId: r.id, opcoes: ["o1"])
        assertTest(m.atual?.votantes == 2 && ledger.idAtual(xis) == xis, "Fusão: sem fusão, dois votantes")
        ledger.disconnected(clientId: "c1")
        ledger.identified(clientId: "c2", name: "Ana")   // Xis passa a ser a Ana que tinha saído: fundir
        assertTest(ledger.idAtual(xis) == ana && ledger.idAtual(ana) == ana && ledger.idAtual("desconhecido") == "desconhecido", "Fusão: `idAtual` segue a fusão")
        m.consolidarVotos()
        assertTest(m.atual?.votantes == 1 && m.atual?.votos == [ana: ["o1"]] && m.atual?.totais == ["o0": 0, "o1": 1, "o2": 0], "Fusão: a pessoa conta uma vez e vale o voto mais recente")
        assertTest(m.atual?.nomes[xis] == nil && m.atual?.nomes[ana] == "Xis", "Fusão: o nome acompanha o voto que ficou")
    }

    // MARK: Espaçador (fake clock): no máximo um por intervalo, o último sempre sai
    do {
        let esp = EspacadorDeEnvio(intervalo: 1)
        var t = Date(timeIntervalSince1970: 1000)
        var agendados: [(TimeInterval, () -> Void)] = []
        var enviados: [Int] = []
        esp.agora = { t }
        esp.agendar = { agendados.append(($0, $1)) }
        assertTest(esp.pedir { enviados.append(1) } && enviados == [1], "Espaçador: o primeiro pedido sai na hora")
        assertTest(!esp.pedir { enviados.append(2) } && enviados == [1] && agendados.count == 1 && agendados[0].0 == 1, "Espaçador: dentro do intervalo espera")
        t = t.addingTimeInterval(0.3)
        _ = esp.pedir { enviados.append(3) }
        assertTest(agendados.count == 1, "Espaçador: vários pedidos, um só agendamento")
        t = t.addingTimeInterval(0.7)
        agendados[0].1()
        assertTest(enviados == [1, 3], "Espaçador: no fim do intervalo sai só o ÚLTIMO pedido (envio final garantido)")
        _ = esp.pedir { enviados.append(4) }
        esp.reiniciar()
        agendados.last?.1()
        assertTest(enviados == [1, 3], "Espaçador: reiniciar descarta o pedido pendente")
        t = t.addingTimeInterval(5)
        assertTest(esp.pedir { enviados.append(5) }, "Espaçador: reiniciado, o próximo sai na hora")
    }

    // MARK: ViewModel: coalescência, identidade hostil, começo de transmissão
    do {
        let (vm, _, servidor) = montarVM(true, false)
        let pasta = preparar(vm)
        defer { try? FileManager.default.removeItem(at: pasta) }
        var agendados: [() -> Void] = []
        let t0 = Date(timeIntervalSince1970: 5000)
        vm.espacadorDeResultados.agora = { t0 }
        vm.espacadorDeResultados.agendar = { _, f in agendados.append(f) }
        vm.abrirSala()
        entrar(vm, "a1", "10.0.0.1", "Ana"); entrar(vm, "b1", "10.0.0.2", "Bia"); entrar(vm, "c1", "10.0.0.3", "Caio")
        await esperar()
        _ = vm.abrirEnquete(pergunta: "Qual?", opcoes: ops, multipla: false, anonima: true)
        let id = vm.enquetes.atual?.id ?? ""
        servidor.mensagensDeEnquete.removeAll()
        func resultadosPara(_ c: String) -> Int { servidor.mensagensDeEnquete.filter { $0.type == "POLL_RESULT" && $0.clientId == c }.count }
        for (c, o) in [("a1", "o0"), ("b1", "o1"), ("c1", "o1")] {
            vm.didReceivePollVote(clientId: c, pollId: id, options: [o])
            await esperar()
        }
        assertTest(vm.enquetes.atual?.votantes == 3, "Coalescência: o painel do anfitrião vê os 3 votos na hora")
        assertTest(servidor.mensagensDeEnquete.count == 3 && resultadosPara("a1") == 1 && resultadosPara("b1") == 1 && resultadosPara("c1") == 1 && agendados.count == 1,
                   "Coalescência: cada votante recebe o seu na hora e o espalhamento fica para depois (um só agendamento)")
        agendados.removeFirst()()
        assertTest(servidor.mensagensDeEnquete.count == 6 && resultadosPara("a1") == 2 && servidor.mensagensDeEnquete.last?.payload["voters"] as? Int == 3,
                   "Coalescência: o envio final leva os últimos totais a todos que votaram, uma vez só")
        vm.didReceivePollVote(clientId: "a1", pollId: id, options: ["o2"])
        await esperar()
        vm.encerrarEnquete()
        let antes = servidor.mensagensDeEnquete.count
        agendados.removeFirst()()
        assertTest(servidor.mensagensDeEnquete.count == antes, "Coalescência: pedido pendente de enquete encerrada não envia nada")

        // Identidade hostil: alguém digita o nome de quem votou e saiu. Nunca recebe o voto.
        _ = vm.abrirEnquete(pergunta: "Outra?", opcoes: ops, multipla: false, anonima: true)
        let id2 = vm.enquetes.atual?.id ?? ""
        vm.didReceivePollVote(clientId: "b1", pollId: id2, options: ["o2"])
        await esperar()
        vm.didClientDisconnect(clientId: "b1")
        await esperar()
        servidor.mensagensDeEnquete.removeAll()
        entrar(vm, "m1", "10.0.0.99", "bia")
        await esperar()
        vm.didReceivePollVote(clientId: "c1", pollId: id2, options: ["o1"])
        await esperar()
        agendados.forEach { $0() }
        let paraMallory = servidor.mensagensDeEnquete.filter { $0.clientId == "m1" }
        assertTest(paraMallory.allSatisfy { Set($0.payload.keys).isSubset(of: ["id", "totals", "voters"]) },
                   "Hostil: quem digita o nome de um votante que saiu não recebe `mine` nem campo que revele a escolha")
        assertTest(vm.enquetes.atual?.votantes == 2, "Hostil: o voto da Bia continua sendo um só (a pessoa foi reconhecida pelo nome)")
        // Reconexão com voto guardado: o navegador reenvia e o total não dobra.
        vm.didReceivePollVote(clientId: "m1", pollId: id2, options: ["o2"])
        await esperar()
        assertTest(vm.enquetes.atual?.votantes == 2 && vm.enquetes.atual?.totais["o2"] == 1, "Reconexão: reenviar o voto guardado não conta duas vezes")
    }
    do {
        // Uma transmissão que começa NÃO encerra a enquete da sala de espera: ela segue aberta, com os votos,
        // e quem votou e saiu antes do começo continua sendo a mesma pessoa ao voltar (não vota duas vezes).
        let (vm, _, servidor) = montarVM(true, false)
        let pasta = preparar(vm)
        defer { try? FileManager.default.removeItem(at: pasta) }
        vm.abrirSala()
        entrar(vm, "a1", "10.0.0.1", "Ana")
        entrar(vm, "b1", "10.0.0.2", "Bia")
        await esperar()
        _ = vm.abrirEnquete(pergunta: "Espera?", opcoes: ops, multipla: false, anonima: false)
        let id = vm.enquetes.atual?.id ?? ""
        vm.didReceivePollVote(clientId: "a1", pollId: id, options: ["o0"])
        await esperar()
        vm.didClientDisconnect(clientId: "a1")   // Ana vota e sai da sala antes do começo
        await esperar()
        servidor.mensagensDeEnquete.removeAll()
        vm.startStream()
        await esperar()
        assertTest(vm.enquetes.temEnqueteAberta && !servidor.mensagensDeEnquete.contains { $0.type == "POLL_CLOSED" },
                   "Começo: a enquete aberta na sala de espera continua aberta e ninguém recebe POLL_CLOSED")
        assertTest(vm.recadoDaEnquete == nil, "Começo: o painel não fala em encerramento")
        assertTest(servidor.retratoDaEnquete?["state"] as? String == "open", "Começo: o retrato aberto continua no CONNECTED")
        let turma = vm.enquetes.atual.map { $0.turma(entre: vm.ledger.todos()) }
        assertTest(turma?.votaram == 1 && turma?.naoVotaram.compactMap(\.nome) == ["Bia"],
                   "Começo: quem votou e saiu continua contado, e Bia segue entre os que não votaram")
        entrar(vm, "a2", "10.0.0.1", "Ana")      // Ana volta já com a transmissão no ar
        await esperar()
        vm.didReceivePollVote(clientId: "a2", pollId: id, options: ["o1"])
        await esperar()
        assertTest(vm.enquetes.atual?.votantes == 1 && vm.enquetes.atual?.votos.values.first == ["o1"],
                   "Começo: Ana, ao voltar, é a mesma pessoa e o voto dela só troca (não conta duas vezes)")
        vm.stopStream()
        await esperar()
        assertTest(!vm.enquetes.temEnqueteAberta, "Fim: parar a transmissão encerra a enquete")
        let csv = ((try? FileManager.default.contentsOfDirectory(at: vm.pastaDasEnquetes, includingPropertiesForKeys: nil)) ?? []).first.flatMap { try? String(contentsOf: $0, encoding: .utf8) } ?? ""
        assertTest(csv.contains("Espera?;Escolha única;Não;Swift;0;0%") && csv.contains("Espera?;Escolha única;Não;JS;1;100%;Ana"), "Fim: a enquete da espera entra no CSV da transmissão com o voto atual")

        // Resultado encerrado antes da transmissão também sai do retrato.
        let (vm2, _, servidor2) = montarVM(true, false)
        let pasta2 = preparar(vm2)
        defer { try? FileManager.default.removeItem(at: pasta2) }
        vm2.abrirSala()
        _ = vm2.abrirEnquete(pergunta: "Velha?", opcoes: ops, multipla: false, anonima: false)
        vm2.encerrarEnquete()
        assertTest(servidor2.retratoDaEnquete?["state"] as? String == "closed", "Começo: antes de começar, o retrato encerrado está no CONNECTED")
        vm2.startStream()
        await esperar()
        assertTest(servidor2.retratoDaEnquete == nil && vm2.enquetes.atual != nil, "Começo: ao começar, o retrato some do CONNECTED mas o painel mantém a última")
        vm2.stopStream()
        await esperar()
        let rascunho = RascunhoDaEnquete()
        assertTest(rascunho.campos.count == 2 && vm.rascunhoDaEnquete.pergunta.isEmpty && vm.rascunhoDaEnquete.campos.count == 2, "Rascunho: o formulário vive no ViewModel, começa vazio com 2 opções")
    }
    do {
        // A sala fecha e reabre: o retrato volta ao servidor.
        let (vm, _, servidor) = montarVM(true, false)
        let pasta = preparar(vm)
        defer { try? FileManager.default.removeItem(at: pasta) }
        vm.abrirSala()
        _ = vm.abrirEnquete(pergunta: "Fica?", opcoes: ops, multipla: false, anonima: false)
        vm.fecharSala()
        await esperar()
        assertTest(!vm.enquetes.temEnqueteAberta && ((try? FileManager.default.contentsOfDirectory(atPath: vm.pastaDasEnquetes.path)) ?? []).count == 1,
                   "Enquete: fechar a sala de propósito encerra a enquete e grava o CSV (sem transmissão)")
        servidor.publishPoll(nil)
        vm.abrirSala()
        assertTest(servidor.retratoDaEnquete?["id"] as? String == vm.enquetes.atual?.id, "Enquete: a sala que reabre devolve o retrato ao servidor")
    }
}
