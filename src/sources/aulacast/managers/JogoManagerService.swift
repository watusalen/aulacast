import Foundation

/// Fila, mesas e ranking do jogo de 21 (ADR-013), sem rede: quem aperta Jogar entra na fila; quando a
/// fila junta `lugares` pessoas, abre uma mesa. Quem sai deixa a mesa seguir sem ela; quem volta paga
/// uma penalidade. Só o MainActor o usa (como o `EnqueteManagerService`); os prazos vêm de `agendar`.
public final class JogoManagerService: ObservableObject {
    // MARK: Regras
    public static let saldoInicial = 500
    public static let apostaMinima = 10
    public static let fichas = [10, 20, 50, 100]
    public static let lugaresPermitidos = 2...6
    public static let lugaresPadrao = 4
    public static let prazoDaAposta: TimeInterval = 20
    public static let prazoDaJogada: TimeInterval = 15
    public static let ritmoDaBanca: TimeInterval = 1
    public static let pausaEntreRodadas: TimeInterval = 6
    /// Quem volta à mesa depois de sair perde esta parte dos pontos e espera uma rodada.
    public static let penalidadeDaVolta = 0.25
    /// Quantas rodadas seguidas a última aposta se repete sozinha quando o prazo acaba sem aposta.
    public static let repeticoesDaAposta = 2

    // MARK: Configuração do anfitrião
    @Published public private(set) var habilitado = true
    @Published public private(set) var lugares = JogoManagerService.lugaresPadrao
    /// O que o painel do anfitrião mostra: contagens e ranking.
    @Published public private(set) var resumo = ResumoDoJogo()

    /// Quem precisa de um estado novo (pessoas da mesa ou da fila). O ViewModel monta e envia.
    public var aoMudar: (Set<String>) -> Void = { _ in }
    /// Agenda uma ação depois de `espera` segundos. Trocável nos testes.
    public var agendar: (TimeInterval, @escaping () -> Void) -> Void = { espera, acao in
        DispatchQueue.main.asyncAfter(deadline: .now() + espera, execute: acao)
    }
    public var agora: () -> Date = Date.init
    /// Como embaralhar um baralho novo. Trocável nos testes (ordem fixa).
    public var criarBaralho: () -> Baralho = { Baralho() }

    // MARK: Estado
    struct Carteira {
        var nome: String
        var saldo = JogoManagerService.saldoInicial
        var ganhos = 0
        var jogou = false
    }
    public struct Assento: Equatable {
        public let pessoaId: String
        public var nome: String
        public var aposta = 0
        /// Última aposta, para repetir sozinha quando o prazo acaba.
        public var base = 0
        public var cartas: [Carta] = []
        public var participa = false
        public var estado: Estado = .espera
        public var dobrou = false
        public var ausente = false
        /// Rodadas que ainda faltam esperar depois de voltar à mesa.
        public var castigo = 0
        public var delta = 0
        public var desfecho: Desfecho?
        /// Parou porque o prazo da jogada acabou (o selo diz "Tempo esgotado", não "Parou").
        public var tempoEsgotado = false
        /// A aposta desta rodada foi repetida sozinha (o prazo acabou sem aposta).
        public var apostaRepetida = false
        /// Rodadas seguidas com a aposta repetida sozinha: depois de duas, para de repetir.
        public var repeticoes = 0
        public enum Estado: String { case espera, parou, estourou, blackjack, saiu, fora }
    }
    public enum Fase: String { case apostando, jogando, banca, fim }
    public struct Mesa {
        public let id: Int
        public var assentos: [Assento]
        public var fase: Fase = .apostando
        public var banca: [Carta] = []
        public var revelada = false
        public var vez: Int?
        public var rodada = 1
        public var mensagem = "Façam suas apostas"
        public var prazo: Date?
        var baralho: Baralho
        /// Sobe a cada mudança de fase: um prazo agendado antes dela vale zero.
        var geracao = 0
    }
    public enum Entrada: Equatable { case desligado, naFila, naMesa, voltou }
    public enum Jogada: String { case pedir, parar, dobrar }

    private(set) var carteiras: [String: Carteira] = [:]
    private(set) var fila: [(pessoaId: String, nome: String)] = []
    public private(set) var mesas: [Int: Mesa] = [:]
    private var mesaDe: [String: Int] = [:]
    private var proximaMesa = 1

    public init() {}

    // MARK: Configuração
    public func definirHabilitado(_ ligado: Bool) {
        guard ligado != habilitado else { return }
        habilitado = ligado
        if !ligado { encerrarTudo() } else { atualizarResumo() }
    }

    /// Vale para as próximas mesas; as que já jogam seguem como estão. A fila que já tem gente de sobra abre mesa.
    public func definirLugares(_ n: Int) {
        let v = min(max(n, Self.lugaresPermitidos.lowerBound), Self.lugaresPermitidos.upperBound)
        guard v != lugares else { return }
        lugares = v
        formarMesas()
        avisarFila()
        atualizarResumo()
    }

    // MARK: Entrar e sair
    @discardableResult
    public func entrar(pessoaId: String, nome: String) -> Entrada {
        guard habilitado else { return .desligado }
        if carteiras[pessoaId] == nil { carteiras[pessoaId] = Carteira(nome: nome) } else { carteiras[pessoaId]?.nome = nome }
        if let id = mesaDe[pessoaId], var m = mesas[id], let i = m.assentos.firstIndex(where: { $0.pessoaId == pessoaId }) {
            guard m.assentos[i].ausente else { return .naMesa }
            // Volta à mesa que seguiu sem ela: perde uma parte dos pontos e espera uma rodada.
            let antes = carteiras[pessoaId]?.saldo ?? 0
            let depois = Int((Double(antes) * (1 - Self.penalidadeDaVolta)).rounded())
            carteiras[pessoaId]?.saldo = depois
            carteiras[pessoaId]?.ganhos += depois - antes
            m.assentos[i].ausente = false
            m.assentos[i].nome = nome
            m.assentos[i].castigo = 1
            m.mensagem = "\(nome) voltou (−\(Int(Self.penalidadeDaVolta * 100))%)"
            mesas[id] = m
            avisarMesa(m)
            atualizarResumo()
            return .voltou
        }
        if fila.contains(where: { $0.pessoaId == pessoaId }) { return .naFila }
        fila.append((pessoaId, nome))
        formarMesas()
        avisarFila()
        atualizarResumo()
        return mesaDe[pessoaId] != nil ? .naMesa : .naFila
    }

    /// Saiu da fila ou da mesa (botão Sair, ou todas as conexões dela caíram).
    public func sair(pessoaId: String) {
        if let i = fila.firstIndex(where: { $0.pessoaId == pessoaId }) {
            fila.remove(at: i)
            aoMudar([pessoaId])
            avisarFila()
            atualizarResumo()
            return
        }
        guard let id = mesaDe[pessoaId], var m = mesas[id], let i = m.assentos.firstIndex(where: { $0.pessoaId == pessoaId }) else { return }
        if m.assentos[i].ausente {
            // Já tinha saído e apertou Fechar: larga o lugar de vez (sem "Voltar à mesa"); pode ir para a fila de novo.
            mesaDe[pessoaId] = nil
            aoMudar([pessoaId])
            return
        }
        m.assentos[i].ausente = true
        if m.fase == .apostando { m.assentos[i].aposta = 0 }
        var vezDela = false
        if m.fase == .jogando, m.assentos[i].participa, m.assentos[i].estado == .espera {
            // A mão fica como está e enfrenta a banca (não perde a aposta por ter saído).
            m.assentos[i].estado = .parou
            vezDela = m.vez == i
        }
        m.mensagem = "\(m.assentos[i].nome) saiu. A mesa continua"
        mesas[id] = m
        if m.assentos.allSatisfy(\.ausente) {
            fecharMesa(id, tambemAvisar: [pessoaId])
            atualizarResumo()
            return
        }
        aoMudar([pessoaId])
        if m.fase == .apostando, apostasCompletas(m) { comecarRodada(id) }
        else if vezDela { proximaVez(id, depoisDe: i) }
        else { avisarMesa(mesas[id]!) }
        atualizarResumo()
    }

    public func estaNoJogo(pessoaId: String) -> Bool {
        fila.contains { $0.pessoaId == pessoaId } || (mesaDe[pessoaId].flatMap { mesas[$0] }?.assentos.first { $0.pessoaId == pessoaId }?.ausente == false)
    }

    /// Fim do jogo para todos: a transmissão começou ou o anfitrião desligou. Sem penalidade.
    public func encerrarTudo() {
        let afetados = todosOsEnvolvidos()
        // A aposta de uma mão ainda não resolvida volta para quem apostou (ela já tinha saído do saldo).
        for m in mesas.values where m.fase == .jogando || m.fase == .banca {
            for a in m.assentos where a.participa { carteiras[a.pessoaId]?.saldo += a.aposta }
        }
        mesas.removeAll()
        mesaDe.removeAll()
        fila.removeAll()
        aoMudar(afetados)
        atualizarResumo()
    }

    // MARK: Jogadas
    public func apostar(pessoaId: String, valor: Int) {
        guard let (id, i) = achar(pessoaId), var m = mesas[id], m.fase == .apostando, podeApostar(m.assentos[i]),
              valor >= Self.apostaMinima, valor % Self.apostaMinima == 0,
              valor <= (carteiras[pessoaId]?.saldo ?? 0) else { return }
        m.assentos[i].aposta = valor
        m.assentos[i].repeticoes = 0
        m.assentos[i].apostaRepetida = false
        mesas[id] = m
        if apostasCompletas(m) { comecarRodada(id) } else { avisarMesa(m) }
    }

    public func jogar(pessoaId: String, _ jogada: Jogada) {
        guard let (id, i) = achar(pessoaId), var m = mesas[id], m.fase == .jogando, m.vez == i,
              m.assentos[i].estado == .espera else { return }
        switch jogada {
        case .parar:
            m.assentos[i].estado = .parou
            mesas[id] = m
            proximaVez(id, depoisDe: i)
        case .pedir:
            m.assentos[i].cartas.append(m.baralho.comprar())
            let v = valorDaMao(m.assentos[i].cartas)
            if v.estourou { m.assentos[i].estado = .estourou } else if v.total == 21 { m.assentos[i].estado = .parou }
            mesas[id] = m
            if m.assentos[i].estado == .espera { novoPrazoDaJogada(id) } else { proximaVez(id, depoisDe: i) }
        case .dobrar:
            guard podeDobrar(m.assentos[i], pessoaId: pessoaId) else { return }
            carteiras[pessoaId]?.saldo -= m.assentos[i].aposta
            m.assentos[i].aposta *= 2
            m.assentos[i].dobrou = true
            m.assentos[i].cartas.append(m.baralho.comprar())
            m.assentos[i].estado = valorDaMao(m.assentos[i].cartas).estourou ? .estourou : .parou
            mesas[id] = m
            proximaVez(id, depoisDe: i)
        }
    }

    func podeDobrar(_ a: Assento, pessoaId: String) -> Bool {
        a.cartas.count == 2 && !a.dobrou && a.estado == .espera && (carteiras[pessoaId]?.saldo ?? 0) >= a.aposta
    }

    // MARK: Fila e mesas
    private func formarMesas() {
        while fila.count >= lugares {
            let grupo = Array(fila.prefix(lugares))
            fila.removeFirst(lugares)
            let id = proximaMesa
            proximaMesa += 1
            var m = Mesa(id: id, assentos: grupo.map { Assento(pessoaId: $0.pessoaId, nome: $0.nome) }, baralho: criarBaralho())
            for a in m.assentos { mesaDe[a.pessoaId] = id }
            m.prazo = agora().addingTimeInterval(Self.prazoDaAposta)
            mesas[id] = m
            avisarMesa(m)
            prazoDaAposta(id)
        }
    }

    private func fecharMesa(_ id: Int, tambemAvisar: Set<String> = []) {
        guard let m = mesas.removeValue(forKey: id) else { return }
        let afetados = Set(m.assentos.map(\.pessoaId)).union(tambemAvisar)
        for a in m.assentos where mesaDe[a.pessoaId] == id { mesaDe[a.pessoaId] = nil }
        aoMudar(afetados)
    }

    private func achar(_ pessoaId: String) -> (Int, Int)? {
        guard let id = mesaDe[pessoaId], let m = mesas[id],
              let i = m.assentos.firstIndex(where: { $0.pessoaId == pessoaId }), !m.assentos[i].ausente else { return nil }
        return (id, i)
    }

    private func podeApostar(_ a: Assento) -> Bool { !a.ausente && a.castigo == 0 }
    private func apostasCompletas(_ m: Mesa) -> Bool {
        let aptos = m.assentos.filter(podeApostar)
        return !aptos.isEmpty && aptos.allSatisfy { $0.aposta > 0 }
    }

    // MARK: Rodada
    private func prazoDaAposta(_ id: Int) {
        guard let g = mesas[id]?.geracao else { return }
        agendar(Self.prazoDaAposta) { [weak self] in
            guard let self, var m = self.mesas[id], m.geracao == g, m.fase == .apostando else { return }
            for i in m.assentos.indices where self.podeApostar(m.assentos[i]) && m.assentos[i].aposta == 0 {
                let saldo = self.carteiras[m.assentos[i].pessoaId]?.saldo ?? 0
                let base = m.assentos[i].base
                if base > 0, saldo >= base, m.assentos[i].repeticoes < Self.repeticoesDaAposta {
                    m.assentos[i].aposta = base
                    m.assentos[i].apostaRepetida = true
                    m.assentos[i].repeticoes += 1
                }
            }
            self.mesas[id] = m
            if m.assentos.contains(where: { $0.aposta > 0 && self.podeApostar($0) }) { self.comecarRodada(id) }
            else {
                // Ninguém apostou: dá mais um prazo em vez de dar cartas para ninguém. Se quem está na mesa só
                // não pode apostar por estar de castigo, o castigo acaba aqui (senão a mesa ficaria parada para sempre).
                if !m.assentos.contains(where: self.podeApostar) {
                    for i in m.assentos.indices where !m.assentos[i].ausente && m.assentos[i].castigo > 0 { m.assentos[i].castigo -= 1 }
                }
                m.geracao += 1
                m.prazo = self.agora().addingTimeInterval(Self.prazoDaAposta)
                self.mesas[id] = m
                self.avisarMesa(m)
                self.prazoDaAposta(id)
            }
        }
    }

    private func comecarRodada(_ id: Int) {
        guard var m = mesas[id] else { return }
        m.geracao += 1
        m.banca = []
        m.revelada = false
        for i in m.assentos.indices {
            m.assentos[i].cartas = []
            m.assentos[i].dobrou = false
            m.assentos[i].delta = 0
            m.assentos[i].desfecho = nil
            m.assentos[i].tempoEsgotado = false
            let a = m.assentos[i]
            let saldo = carteiras[a.pessoaId]?.saldo ?? 0
            if podeApostar(a), a.aposta > 0, a.aposta <= saldo {
                carteiras[a.pessoaId]?.saldo -= a.aposta
                carteiras[a.pessoaId]?.jogou = true
                m.assentos[i].base = a.aposta
                m.assentos[i].participa = true
                m.assentos[i].estado = .espera
            } else {
                if !a.ausente, a.castigo > 0 { m.assentos[i].castigo -= 1 }
                m.assentos[i].participa = false
                m.assentos[i].aposta = 0
                m.assentos[i].apostaRepetida = false
                m.assentos[i].estado = .fora
            }
        }
        for _ in 0..<2 {
            for i in m.assentos.indices where m.assentos[i].participa { m.assentos[i].cartas.append(m.baralho.comprar()) }
            m.banca.append(m.baralho.comprar())
        }
        for i in m.assentos.indices where m.assentos[i].participa && valorDaMao(m.assentos[i].cartas).blackjack {
            m.assentos[i].estado = .blackjack
        }
        m.fase = .jogando
        m.prazo = nil
        mesas[id] = m
        if valorDaMao(m.banca).blackjack {
            m.mensagem = "A banca tem blackjack"
            m.revelada = true
            m.vez = nil
            mesas[id] = m
            avisarMesa(m)
            let g = m.geracao
            agendar(Self.ritmoDaBanca) { [weak self] in
                guard let self, let atual = self.mesas[id], atual.geracao == g else { return }
                self.resolver(id)
            }
            return
        }
        proximaVez(id, depoisDe: -1)
    }

    private func proximaVez(_ id: Int, depoisDe i: Int) {
        guard var m = mesas[id] else { return }
        m.geracao += 1
        guard let n = m.assentos.indices.first(where: { $0 > i && m.assentos[$0].participa && m.assentos[$0].estado == .espera }) else {
            m.vez = nil
            mesas[id] = m
            banca(id)
            return
        }
        m.vez = n
        m.mensagem = "Vez de \(m.assentos[n].nome)"
        m.prazo = agora().addingTimeInterval(Self.prazoDaJogada)
        mesas[id] = m
        avisarMesa(m)
        prazoDaJogada(id, geracao: m.geracao)
    }

    private func novoPrazoDaJogada(_ id: Int) {
        guard var m = mesas[id] else { return }
        m.geracao += 1
        m.prazo = agora().addingTimeInterval(Self.prazoDaJogada)
        mesas[id] = m
        avisarMesa(m)
        prazoDaJogada(id, geracao: m.geracao)
    }

    private func prazoDaJogada(_ id: Int, geracao g: Int) {
        agendar(Self.prazoDaJogada) { [weak self] in
            guard let self, var m = self.mesas[id], m.geracao == g, m.fase == .jogando, let v = m.vez else { return }
            m.assentos[v].tempoEsgotado = true
            self.mesas[id] = m
            self.jogar(pessoaId: m.assentos[v].pessoaId, .parar)
        }
    }

    private func banca(_ id: Int) {
        guard var m = mesas[id] else { return }
        m.geracao += 1
        m.fase = .banca
        m.revelada = true
        m.vez = nil
        m.prazo = nil
        m.mensagem = "A banca revela a carta"
        mesas[id] = m
        avisarMesa(m)
        let alguemParou = m.assentos.contains { $0.estado == .parou }
        comprarDaBanca(id, geracao: m.geracao, alguemParou: alguemParou)
    }

    private func comprarDaBanca(_ id: Int, geracao g: Int, alguemParou: Bool) {
        agendar(Self.ritmoDaBanca) { [weak self] in
            guard let self, var m = self.mesas[id], m.geracao == g else { return }
            if alguemParou, valorDaMao(m.banca).total < 17 {
                m.banca.append(m.baralho.comprar())
                self.mesas[id] = m
                self.avisarMesa(m)
                self.comprarDaBanca(id, geracao: g, alguemParou: alguemParou)
            } else {
                self.resolver(id)
            }
        }
    }

    private func resolver(_ id: Int) {
        guard var m = mesas[id] else { return }
        m.geracao += 1
        m.revelada = true
        m.fase = .fim
        m.vez = nil
        for i in m.assentos.indices where m.assentos[i].participa {
            let a = m.assentos[i]
            var retorno = 0
            var desfecho = Desfecho.derrota
            if a.estado == .saiu {
                desfecho = .derrota
            } else {
                (retorno, desfecho) = pagamento(aposta: a.aposta, mao: a.cartas, banca: m.banca)
            }
            carteiras[a.pessoaId]?.saldo += retorno
            carteiras[a.pessoaId]?.ganhos += retorno - a.aposta
            m.assentos[i].delta = retorno - a.aposta
            m.assentos[i].desfecho = desfecho
        }
        m.mensagem = "Fim da rodada \(m.rodada)"
        m.prazo = agora().addingTimeInterval(Self.pausaEntreRodadas)
        mesas[id] = m
        avisarMesa(m)
        atualizarResumo()
        let g = m.geracao
        agendar(Self.pausaEntreRodadas) { [weak self] in
            guard let self, let atual = self.mesas[id], atual.geracao == g else { return }
            self.proximaRodada(id)
        }
    }

    private func proximaRodada(_ id: Int) {
        guard var m = mesas[id] else { return }
        m.geracao += 1
        m.rodada += 1
        m.banca = []
        m.revelada = false
        m.vez = nil
        for i in m.assentos.indices {
            let p = m.assentos[i].pessoaId
            if (carteiras[p]?.saldo ?? 0) < Self.apostaMinima { carteiras[p]?.saldo = Self.saldoInicial }
            m.assentos[i].cartas = []
            m.assentos[i].participa = false
            m.assentos[i].estado = .espera
            m.assentos[i].delta = 0
            m.assentos[i].desfecho = nil
            m.assentos[i].aposta = 0
            m.assentos[i].tempoEsgotado = false
            m.assentos[i].apostaRepetida = false
        }
        // Quem espera na fila senta no lugar de quem saiu (a mesa não fica com cadeira vazia e a fila não trava).
        var saiuDaFila = false
        var largaram: Set<String> = []
        while let novo = fila.first, let livre = m.assentos.firstIndex(where: \.ausente) {
            // Se quem chega já teve um lugar nesta mesa (saiu e apertou Fechar), senta nele: a mesma pessoa
            // nunca fica em dois lugares.
            let i = m.assentos.firstIndex { $0.ausente && $0.pessoaId == novo.pessoaId } ?? livre
            let antigo = m.assentos[i].pessoaId
            if antigo != novo.pessoaId, mesaDe[antigo] == id { mesaDe[antigo] = nil; largaram.insert(antigo) }
            fila.removeFirst()
            m.assentos[i] = Assento(pessoaId: novo.pessoaId, nome: novo.nome)
            mesaDe[novo.pessoaId] = id
            saiuDaFila = true
        }
        m.fase = .apostando
        m.mensagem = "Façam suas apostas"
        m.prazo = agora().addingTimeInterval(Self.prazoDaAposta)
        mesas[id] = m
        avisarMesa(m)
        if saiuDaFila { avisarFila(); aoMudar(largaram); atualizarResumo() }
        prazoDaAposta(id)
    }

    // MARK: Avisos e resumo
    private func todosOsEnvolvidos() -> Set<String> {
        Set(fila.map(\.pessoaId)).union(mesaDe.keys)
    }

    private func avisarMesa(_ m: Mesa) {
        aoMudar(Set(m.assentos.map(\.pessoaId)))
        atualizarResumo()
    }

    private func avisarFila() {
        aoMudar(Set(fila.map(\.pessoaId)))
    }

    private func atualizarResumo() {
        let jogando = mesas.values.reduce(0) { $0 + $1.assentos.filter { !$0.ausente }.count }
        resumo = ResumoDoJogo(mesas: mesas.count, jogando: jogando, naFila: fila.count, ranking: ranking())
    }

    // MARK: Ranking
    /// Quem mais ganhou pontos nesta aula, do maior para o menor. Só entra quem apostou em alguma rodada.
    public func ranking() -> [LinhaDoRanking] {
        let ordenado = carteiras.filter { $0.value.jogou }
            .sorted { ($0.value.ganhos, $1.value.nome) > ($1.value.ganhos, $0.value.nome) }
        // Mesma pontuação, mesma posição (1, 1, 3).
        return ordenado.map { e in
            let acima = ordenado.filter { $0.value.ganhos > e.value.ganhos }.count
            return LinhaDoRanking(posicao: acima + 1, pessoaId: e.key, nome: e.value.nome, ganhos: e.value.ganhos)
        }
    }

    /// Começa o ranking do zero (os saldos das mesas em andamento não mudam).
    public func zerarRanking() {
        for k in Array(carteiras.keys) {
            carteiras[k]?.ganhos = 0
            carteiras[k]?.jogou = false
        }
        atualizarResumo()
        aoMudar(todosOsEnvolvidos())
    }

    /// A sala fechou: some tudo (mesas, fila, saldos e ranking).
    public func novaAula() {
        encerrarTudo()
        carteiras.removeAll()
        atualizarResumo()
    }

    // MARK: O que vai para cada participante
    /// Estado do jogo para uma pessoa (`GAME_STATE`). Nunca traz a carta fechada da banca nem a de ninguém além do que a mesa vê.
    public func visao(de pessoaId: String) -> [String: Any] {
        var out: [String: Any] = ["habilitado": habilitado, "lugares": lugares, "fichas": Self.fichas]
        if let id = mesaDe[pessoaId], let m = mesas[id], let eu = m.assentos.first(where: { $0.pessoaId == pessoaId }) {
            let ativa = !eu.ausente
            out["estado"] = ativa ? "mesa" : "fora"
            out["mesa"] = visaoDaMesa(m, pessoaId: pessoaId)
            if !ativa { out["estado"] = "fora"; out["podeVoltar"] = true; out["penalidade"] = Int(Self.penalidadeDaVolta * 100) }
        } else if let i = fila.firstIndex(where: { $0.pessoaId == pessoaId }) {
            out["estado"] = "fila"
            out["fila"] = ["posicao": i + 1, "total": fila.count, "lugares": lugares]
        } else {
            out["estado"] = "fora"
        }
        if let c = carteiras[pessoaId] { out["saldo"] = c.saldo; out["ganhos"] = c.ganhos }
        out["ranking"] = rankingParaParticipante(pessoaId)
        return out
    }

    private func rankingParaParticipante(_ pessoaId: String) -> [String: Any] {
        let r = ranking()
        var o: [String: Any] = ["top": r.prefix(3).map { ["posicao": $0.posicao, "nome": $0.nome, "ganhos": $0.ganhos, "voce": $0.pessoaId == pessoaId] as [String: Any] }]
        if let eu = r.first(where: { $0.pessoaId == pessoaId }) { o["voce"] = ["posicao": eu.posicao, "ganhos": eu.ganhos] }
        o["total"] = r.count
        return o
    }

    private func visaoDaMesa(_ m: Mesa, pessoaId: String) -> [String: Any] {
        let bancaCartas: [String] = m.banca.enumerated().map { $0.offset == 1 && !m.revelada ? "??" : $0.element.codigo }
        var bancaTotal: Int?
        if !m.banca.isEmpty { bancaTotal = m.revelada ? valorDaMao(m.banca).total : m.banca[0].pontos }
        // Ás aberto com a outra fechada: "1 / 11", como nas mãos dos jogadores.
        let bancaRotulo = !m.banca.isEmpty && !m.revelada && m.banca[0].valor == "A" ? "1 / 11" : (bancaTotal.map(String.init) ?? "")
        let assentos: [[String: Any]] = m.assentos.enumerated().map { i, a in
            let v = valorDaMao(a.cartas)
            var d: [String: Any] = [
                "nome": a.nome, "voce": a.pessoaId == pessoaId, "saldo": carteiras[a.pessoaId]?.saldo ?? 0, "aposta": a.aposta,
                "cartas": a.cartas.map(\.codigo), "total": a.cartas.isEmpty ? "" : v.rotulo, "estado": a.estado.rawValue,
                "ausente": a.ausente, "castigo": a.castigo, "participa": a.participa, "dobrou": a.dobrou,
                "vez": m.vez == i && m.fase == .jogando,
                "tempoEsgotado": a.tempoEsgotado, "apostaRepetida": a.apostaRepetida
            ]
            if m.fase == .fim, a.participa { d["delta"] = a.delta; d["desfecho"] = a.desfecho?.rawValue ?? "" }
            return d
        }
        var out: [String: Any] = [
            "id": m.id, "rodada": m.rodada, "fase": m.fase.rawValue, "mensagem": m.mensagem,
            "banca": ["cartas": bancaCartas, "total": bancaTotal ?? 0, "rotulo": bancaRotulo], "assentos": assentos
        ]
        if let p = m.prazo { out["restam"] = max(0, Int(p.timeIntervalSince(agora()).rounded(.up))) }
        if let i = m.assentos.firstIndex(where: { $0.pessoaId == pessoaId }) {
            let a = m.assentos[i]
            let minha = m.fase == .jogando && m.vez == i && a.estado == .espera
            out["acoes"] = ["pedir": minha, "parar": minha, "dobrar": minha && podeDobrar(a, pessoaId: pessoaId)]
            out["podeApostar"] = m.fase == .apostando && podeApostar(a)
            out["apostou"] = a.aposta
        }
        return out
    }
}

public struct LinhaDoRanking: Equatable, Identifiable {
    public let posicao: Int
    public let pessoaId: String
    public let nome: String
    public let ganhos: Int
    public var id: String { pessoaId }
}

public struct ResumoDoJogo: Equatable {
    public var mesas = 0
    public var jogando = 0
    public var naFila = 0
    public var ranking: [LinhaDoRanking] = []
}
