import Foundation
import AulaCastCore

/// Testes CORE do jogo de 21 (ADR-013): cartas, pagamento, fila, mesa, saída/volta e ranking. Sem rede nem relógio real.
@MainActor
func testesJogo(_ assertTest: (Bool, String) -> Void) async {
    print("\n--- [47] Jogo de 21 ---")
    func c(_ s: String) -> Carta { Carta.de(s)! }
    func mao(_ s: String...) -> [Carta] { s.map(c) }

    // Valor da mão
    assertTest(valorDaMao(mao("AS", "KH")).blackjack, "21: ás + figura é blackjack")
    assertTest(valorDaMao(mao("AS", "AH", "9D")).total == 21, "21: dois ases e um 9 valem 21 (um ás vira 1)")
    assertTest(valorDaMao(mao("KS", "QH", "5D")).estourou, "21: 25 estoura")
    assertTest(valorDaMao(mao("AS", "6H")).rotulo == "7 / 17", "21: mão suave mostra os dois totais")
    assertTest(!valorDaMao(mao("AS", "5H", "KD")).blackjack, "21: três cartas somando 21 não é blackjack")

    // Pagamento
    let bj = pagamento(aposta: 100, mao: mao("AS", "KH"), banca: mao("9S", "8H"))
    assertTest(bj.retorno == 250 && bj.desfecho == .blackjack, "Pagamento: blackjack paga 3:2")
    assertTest(pagamento(aposta: 100, mao: mao("AS", "KH"), banca: mao("AD", "QH")).desfecho == .empate, "Pagamento: blackjack dos dois empata")
    assertTest(pagamento(aposta: 50, mao: mao("10S", "9H"), banca: mao("10D", "7H")).retorno == 100, "Pagamento: vitória devolve o dobro")
    assertTest(pagamento(aposta: 50, mao: mao("10S", "8H"), banca: mao("10D", "8H")).retorno == 50, "Pagamento: empate devolve a aposta")
    assertTest(pagamento(aposta: 50, mao: mao("KS", "QH", "5D"), banca: mao("10D", "7H")).desfecho == .estouro, "Pagamento: estouro perde")
    assertTest(pagamento(aposta: 50, mao: mao("10S", "6H"), banca: mao("10D", "KH", "5H")).retorno == 100, "Pagamento: banca estourou, quem ficou ganha")

    // Baralho de ordem fixa
    var b = Baralho(ordem: mao("2S"))
    _ = b.comprar()
    assertTest(b.comprar().valor.isEmpty == false, "Baralho: acabando, entra um novo")

    // Mesa: relógio e agenda falsos
    var agenda: [(TimeInterval, () -> Void)] = []
    func novo() -> (JogoManagerService, () -> [String]) {
        let j = JogoManagerService()
        agenda = []
        j.agendar = { t, a in agenda.append((t, a)) }
        j.criarBaralho = { Baralho(ordem: []) }
        j.definirHabilitado(true)
        j.definirLugares(2)
        return (j, { [] })
    }
    func rodar(_ n: Int = 1) { for _ in 0..<n { guard !agenda.isEmpty else { return }; agenda.removeFirst().1() } }

    let (j, _) = novo()
    assertTest(j.entrar(pessoaId: "a", nome: "Ana") == .naFila, "Fila: o primeiro espera")
    assertTest(j.entrar(pessoaId: "b", nome: "Bia") == .naMesa || j.mesas.count == 1, "Fila: com os lugares cheios abre a mesa")
    assertTest(j.mesas.count == 1 && j.resumo.naFila == 0, "Fila: a fila esvazia ao abrir a mesa")

    let off = JogoManagerService()
    off.definirHabilitado(false)
    assertTest(off.entrar(pessoaId: "x", nome: "X") == .desligado, "Jogo desligado: ninguém entra")

    // Rodada: ordem fixa, Ana 10+9, Bia 10+8, banca 10+7
    let (k, _) = novo()
    k.criarBaralho = { Baralho(ordem: ["10S", "10H", "10D", "9S", "8H", "7D"].compactMap(Carta.de) + Array(repeating: Carta("2", .copas), count: 20)) }
    _ = k.entrar(pessoaId: "a", nome: "Ana")
    _ = k.entrar(pessoaId: "b", nome: "Bia")
    k.apostar(pessoaId: "a", valor: 50)
    k.apostar(pessoaId: "b", valor: 20)
    var m = k.mesas[1]!
    assertTest(m.fase == .jogando && m.vez == 0, "Rodada: com todas as apostas, as cartas saem e começa pela esquerda")
    assertTest(m.assentos[0].cartas.count == 2 && m.banca.count == 2, "Rodada: duas cartas para cada e para a banca")
    assertTest((k.visao(de: "a")["mesa"] as? [String: Any]).flatMap { ($0["banca"] as? [String: Any])?["cartas"] as? [String] }?[1] == "??", "Rede: a segunda carta da banca não vai antes da hora")
    k.jogar(pessoaId: "b", .parar)
    assertTest(k.mesas[1]!.vez == 0, "Vez: quem não é a vez não joga")
    k.jogar(pessoaId: "a", .parar)
    k.jogar(pessoaId: "b", .parar)
    rodar(4)
    m = k.mesas[1]!
    assertTest(m.fase == .fim && m.revelada, "Rodada: a banca joga e a rodada termina")
    assertTest(k.ranking().count == 2, "Ranking: entra quem apostou")
    let soma = k.ranking().reduce(0) { $0 + $1.ganhos }
    assertTest(soma == m.assentos.reduce(0) { $0 + $1.delta }, "Ranking: os ganhos batem com os deltas da mesa")

    // Saída e volta
    let (s, _) = novo()
    s.criarBaralho = { Baralho(ordem: ["10S", "10H", "10D", "9S", "8H", "7D"].compactMap(Carta.de) + Array(repeating: Carta("2", .copas), count: 20)) }
    _ = s.entrar(pessoaId: "a", nome: "Ana")
    _ = s.entrar(pessoaId: "b", nome: "Bia")
    s.apostar(pessoaId: "a", valor: 50)
    s.apostar(pessoaId: "b", valor: 20)
    s.sair(pessoaId: "a")
    assertTest(s.mesas[1]?.vez == 1, "Saída: a vez passa para quem segue na mesa")
    assertTest(!s.estaNoJogo(pessoaId: "a"), "Saída: quem saiu não está mais no jogo")
    let saldoAntes = s.visao(de: "a")["saldo"] as? Int ?? -1
    assertTest(saldoAntes == JogoManagerService.saldoInicial - 50, "Saída: a aposta da rodada se perde")
    assertTest(s.entrar(pessoaId: "a", nome: "Ana") == .voltou, "Volta: quem sai e volta cai na mesma mesa")
    let saldoDepois = s.visao(de: "a")["saldo"] as? Int ?? -1
    assertTest(saldoDepois == Int((Double(saldoAntes) * 0.75).rounded()), "Volta: perde 25% dos pontos")
    s.sair(pessoaId: "b")
    s.sair(pessoaId: "a")
    assertTest(s.mesas.isEmpty, "Mesa vazia: fecha")
    assertTest(s.entrar(pessoaId: "a", nome: "Ana") == .naFila, "Mesa vazia: volta pela fila, sem penalidade")

    // Fim de aula
    let (e, _) = novo()
    _ = e.entrar(pessoaId: "a", nome: "Ana")
    _ = e.entrar(pessoaId: "b", nome: "Bia")
    var avisados: Set<String> = []
    e.aoMudar = { avisados.formUnion($0) }
    e.encerrarTudo()
    assertTest(e.mesas.isEmpty && avisados == ["a", "b"], "Transmissão: todos saem na hora e são avisados")

    // Ranking e padrões
    let (r, _) = novo()
    assertTest(JogoManagerService().habilitado, "Padrão: o jogo vem ligado")
    assertTest((r.visao(de: "a")["ranking"] as? [String: Any]) != nil, "Ranking: o participante sempre o vê")
    r.definirLugares(9)
    assertTest(r.lugares == 6, "Lugares: o limite é 6")
    r.definirLugares(1)
    assertTest(r.lugares == 2, "Lugares: o mínimo é 2")

    // Revisão como jogador (dez/2026): fluxo que travava ou tirava pontos sem motivo
    let ordem = { Baralho(ordem: ["10S", "10H", "10D", "9S", "8H", "7D"].compactMap(Carta.de) + Array(repeating: Carta("2", .copas), count: 40)) }

    // Fechar depois de sair: larga o lugar e pode ir para a fila
    let (f, _) = novo()
    f.criarBaralho = ordem
    _ = f.entrar(pessoaId: "a", nome: "Ana")
    _ = f.entrar(pessoaId: "b", nome: "Bia")
    f.sair(pessoaId: "a")
    assertTest(f.visao(de: "a")["podeVoltar"] as? Bool == true, "Fechar: antes, quem saiu pode voltar")
    f.sair(pessoaId: "a")
    assertTest(f.visao(de: "a")["podeVoltar"] == nil && f.visao(de: "a")["estado"] as? String == "fora", "Fechar: larga o lugar de vez")
    assertTest(f.entrar(pessoaId: "a", nome: "Ana") == .naFila, "Fechar: entrar de novo vai para a fila, sem penalidade")

    // Fila: na rodada seguinte, quem espera senta no lugar de quem saiu
    let (q, _) = novo()
    q.criarBaralho = ordem
    _ = q.entrar(pessoaId: "a", nome: "Ana")
    _ = q.entrar(pessoaId: "b", nome: "Bia")
    _ = q.entrar(pessoaId: "c", nome: "Cris")
    assertTest(q.visao(de: "c")["estado"] as? String == "fila", "Fila: a terceira espera")
    q.sair(pessoaId: "b")
    q.apostar(pessoaId: "a", valor: 10)
    q.jogar(pessoaId: "a", .parar)
    rodar(8)
    assertTest(q.visao(de: "c")["estado"] as? String == "mesa", "Fila: quem esperava senta no lugar vago")
    assertTest(q.mesas[1]?.assentos.contains { $0.pessoaId == "c" } == true && q.mesas[1]?.assentos.contains { $0.pessoaId == "b" } == false, "Fila: o lugar de quem saiu passa adiante")
    assertTest(q.visao(de: "b")["podeVoltar"] == nil, "Fila: quem perdeu o lugar não volta mais para ele")

    // Castigo: a mesa não para quando só sobra quem está de castigo
    let (w, _) = novo()
    w.criarBaralho = ordem
    _ = w.entrar(pessoaId: "a", nome: "Ana")
    _ = w.entrar(pessoaId: "b", nome: "Bia")
    w.sair(pessoaId: "a")
    _ = w.entrar(pessoaId: "a", nome: "Ana")
    w.sair(pessoaId: "b")
    rodar(1)
    let podeAgora = (w.visao(de: "a")["mesa"] as? [String: Any])?["podeApostar"] as? Bool
    assertTest(podeAgora == true, "Castigo: com a mesa só de castigo, o castigo acaba no prazo")

    // Saiu no meio da mão: a mão para como está e enfrenta a banca (não perde por ter saído)
    let (h, _) = novo()
    h.criarBaralho = ordem
    _ = h.entrar(pessoaId: "a", nome: "Ana")
    _ = h.entrar(pessoaId: "b", nome: "Bia")
    h.apostar(pessoaId: "a", valor: 50)
    h.apostar(pessoaId: "b", valor: 20)
    h.sair(pessoaId: "a")
    h.jogar(pessoaId: "b", .parar)
    rodar(4)
    assertTest(h.mesas[1]?.assentos[0].desfecho == .vitoria, "Saída: a mão de 19 de quem saiu ainda ganha da banca de 17")

    // Transmissão no meio da rodada: a aposta volta
    let (t, _) = novo()
    t.criarBaralho = ordem
    _ = t.entrar(pessoaId: "a", nome: "Ana")
    _ = t.entrar(pessoaId: "b", nome: "Bia")
    t.apostar(pessoaId: "a", valor: 50)
    t.apostar(pessoaId: "b", valor: 20)
    t.encerrarTudo()
    assertTest(t.visao(de: "a")["saldo"] as? Int == JogoManagerService.saldoInicial, "Transmissão: a aposta em jogo volta para o saldo")

    // Tempo esgotado e aposta repetida aparecem para o jogador
    let (z, _) = novo()
    z.criarBaralho = ordem
    _ = z.entrar(pessoaId: "a", nome: "Ana")
    _ = z.entrar(pessoaId: "b", nome: "Bia")
    z.apostar(pessoaId: "a", valor: 10)
    z.apostar(pessoaId: "b", valor: 10)
    agenda.removeAll { $0.0 == JogoManagerService.prazoDaAposta }
    rodar(1)
    assertTest(z.mesas[1]?.assentos[0].tempoEsgotado == true && z.mesas[1]?.assentos[0].estado == .parou, "Prazo: quem não joga para, marcado como tempo esgotado")

    // Ranking: mesma pontuação, mesma posição
    let (g, _) = novo()
    g.criarBaralho = ordem
    _ = g.entrar(pessoaId: "a", nome: "Ana")
    _ = g.entrar(pessoaId: "b", nome: "Bia")
    g.apostar(pessoaId: "a", valor: 10)
    g.apostar(pessoaId: "b", valor: 10)
    g.encerrarTudo()
    let rk = g.ranking()
    assertTest(rk.count == 2 && rk.allSatisfy { $0.posicao == 1 }, "Ranking: empate divide a mesma posição")
}
