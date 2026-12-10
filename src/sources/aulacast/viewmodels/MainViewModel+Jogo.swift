import Foundation

/// Jogo de 21 na sala de espera (ADR-013): liga o `JogoManagerService` à rede (`GAME_*`) e à tela.
/// Nada daqui toca em captura, codificador ou streamers.
extension MainViewModel {
    /// Chamado uma vez, no `init`: o manager avisa quem precisa de estado novo e o ViewModel o envia.
    func ligarJogo() {
        jogo.aoMudar = { [weak self] pessoas in self?.enviarEstadoDoJogo(a: pessoas) }
        jogo.objectWillChange
            .receive(on: RunLoop.main)
            .sink { [weak self] _ in self?.objectWillChange.send() }
            .store(in: &cancellables)
    }

    /// Estado do jogo a cada conexão identificada das pessoas dadas. O(C) conexões.
    func enviarEstadoDoJogo(a pessoas: Set<String>) {
        for c in clientManager.identifiedClients {
            guard let p = ledger.pessoaId(clientId: c.id), pessoas.contains(p) else { continue }
            serverService.sendGameMessage(type: "GAME_STATE", payload: jogo.visao(de: p), toClient: c.id)
        }
    }

    /// O anfitrião liga ou desliga o jogo: todos recebem o estado novo (o botão some ou aparece).
    public func definirJogoHabilitado(_ ligado: Bool) {
        guard !ligado || podeLigarOJogo else { return }
        jogo.definirHabilitado(ligado)
        enviarEstadoDoJogoATodos()
    }

    func enviarEstadoDoJogoATodos() {
        for c in clientManager.identifiedClients {
            guard let p = ledger.pessoaId(clientId: c.id) else { continue }
            serverService.sendGameMessage(type: "GAME_STATE", payload: jogo.visao(de: p), toClient: c.id)
        }
    }

    /// Quem acabou de se identificar já recebe o estado (jogo ligado ou não, e a mesa, se voltou).
    func enviarEstadoDoJogo(aoIdentificar clientId: String) {
        guard let p = ledger.pessoaId(clientId: clientId) else { return }
        serverService.sendGameMessage(type: "GAME_STATE", payload: jogo.visao(de: p), toClient: clientId)
    }

    /// A transmissão começou (ou voltou da pausa): o jogo acaba na hora para todos, sem penalidade, e fica
    /// desligado. Na pausa o anfitrião pode ligá-lo de novo; ao parar a transmissão ele volta ligado.
    func encerrarJogoDaTransmissao() {
        jogo.definirHabilitado(false)
        jogo.encerrarTudo()
        enviarEstadoDoJogoATodos()
    }

    /// A transmissão parou: de volta à sala de espera, o jogo fica disponível por padrão.
    func religarJogoDaSalaDeEspera() {
        jogo.definirHabilitado(true)
        enviarEstadoDoJogoATodos()
    }

    /// O anfitrião só liga o jogo fora do ar: na sala de espera ou com a transmissão pausada.
    public var podeLigarOJogo: Bool { !isStreaming || isPaused }

    /// Aula nova (a sala fechou de propósito): o ranking e os saldos começam do zero.
    func reiniciarJogoDaAula() {
        jogo.novaAula()
    }

    /// Todas as conexões da pessoa caíram. Uma queda curta (celular bloqueou, Wi-Fi oscilou) não conta como
    /// sair: ela só sai da fila ou da mesa se não voltar em `toleranciaDaQueda`. Enquanto isso, se for a vez
    /// dela, o prazo da jogada faz "parar" (a aposta não é perdida).
    func jogoConexaoCaiu(pessoaId: String?) {
        guard let p = pessoaId, jogo.estaNoJogo(pessoaId: p) else { return }
        guard !pessoaConectada(p) else { return }
        Task { @MainActor [weak self] in
            try? await Task.sleep(nanoseconds: UInt64(Self.toleranciaDaQueda * 1_000_000_000))
            guard let self, !self.pessoaConectada(p) else { return }
            self.jogo.sair(pessoaId: p)
        }
    }

    static let toleranciaDaQueda: TimeInterval = 45

    private func pessoaConectada(_ p: String) -> Bool {
        clientManager.identifiedClients.contains { ledger.pessoaId(clientId: $0.id) == p }
    }

    func receberJogada(clientId: String, tipo: String, valor: Int?, acao: String?) {
        guard let pessoa = ledger.pessoaId(clientId: clientId),
              let nome = ledger.resumo(clientId: clientId)?.nome, !nome.isEmpty else { return }
        // Com a transmissão ao vivo a sala não joga (pausada, joga se o anfitrião ligou): só reenvia o estado.
        guard !isStreaming || isPaused else { enviarEstadoDoJogo(aoIdentificar: clientId); return }
        switch tipo {
        case "GAME_JOIN": jogo.entrar(pessoaId: pessoa, nome: nome)
        case "GAME_LEAVE": jogo.sair(pessoaId: pessoa)
        case "GAME_BET": if let v = valor { jogo.apostar(pessoaId: pessoa, valor: v) }
        case "GAME_ACTION":
            switch acao {
            case "hit": jogo.jogar(pessoaId: pessoa, .pedir)
            case "stand": jogo.jogar(pessoaId: pessoa, .parar)
            case "double": jogo.jogar(pessoaId: pessoa, .dobrar)
            default: break
            }
        default: break
        }
        // Sempre devolve o estado a quem jogou: recusas silenciosas não deixam a tela defasada.
        enviarEstadoDoJogo(aoIdentificar: clientId)
    }
}

extension MainViewModel: GameObserverProtocol {
    public nonisolated func didReceiveGameMessage(clientId: String, type: String, amount: Int?, action: String?) {
        Task { @MainActor in self.receberJogada(clientId: clientId, tipo: type, valor: amount, acao: action) }
    }
}
