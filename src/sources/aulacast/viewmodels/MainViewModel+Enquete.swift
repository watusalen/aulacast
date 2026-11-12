import Foundation

/// Enquetes (ADR-011): liga o `EnqueteManagerService` à rede (mensagens `POLL_*`) e à tela.
/// Nada daqui toca em captura, codificador ou streamers.
extension MainViewModel {
    /// Abre uma enquete. Devolve o erro de validação (para o formulário) ou `nil` se abriu.
    /// Uma nova encerra a anterior: os participantes recebem o resultado dela antes da nova.
    @discardableResult
    public func abrirEnquete(pergunta: String, opcoes: [String], multipla: Bool, anonima: Bool) -> ErroDaEnquete? {
        switch enquetes.abrir(pergunta: pergunta, opcoes: opcoes, multipla: multipla, anonima: anonima) {
        case .failure(let erro):
            return erro
        case .success(let r):
            espacadorDeResultados.reiniciar()
            if let anterior = r.anterior { enviarEncerramento(anterior) }
            recadoDaEnquete = r.anterior == nil ? nil : "A enquete anterior foi encerrada para abrir esta"
            serverService.publishPoll(r.aberta.snapshotParaConexao)
            serverService.sendPollMessage(type: "POLL_OPENED", payload: r.aberta.payloadDeAbertura, toClient: nil)
            return nil
        }
    }

    public func encerrarEnquete() {
        guard let e = enquetes.encerrar() else { return }
        espacadorDeResultados.reiniciar()
        recadoDaEnquete = nil
        enviarEncerramento(e)
        serverService.publishPoll(e.snapshotParaConexao)
    }

    /// Fim da transmissão (parar ou a captura cair): encerra a enquete aberta e entrega as da
    /// transmissão para o CSV. A pausa não passa por aqui.
    func encerrarEnquetesDaTransmissao() -> [Enquete] {
        encerrarEnquete()
        return enquetes.retirarParaSalvar()
    }

    /// Uma transmissão começa: a enquete aberta na sala de espera é encerrada (os números da lista de
    /// presença zeram e quem saiu ganharia id novo para votar de novo), e o retrato do `CONNECTED`
    /// é limpo para quem entrar não receber o resultado da aula anterior. As encerradas seguem no histórico (CSV).
    func prepararEnquetesParaNovaTransmissao() {
        if enquetes.temEnqueteAberta {
            encerrarEnquete()
            recadoDaEnquete = "A enquete foi encerrada porque a transmissão começou"
        }
        serverService.publishPoll(nil)
    }

    /// A sala fecha de propósito: encerra a enquete aberta e grava o CSV (sem isto, enquetes feitas só
    /// na sala de espera nunca seriam salvas).
    func salvarEnquetesAoFecharSala() {
        let lista = encerrarEnquetesDaTransmissao()
        guard !lista.isEmpty else { return }
        let fim = Date()
        Task { await gravarEnquetes(lista, fim: fim) }
    }

    /// Depois de o servidor (re)subir: o retrato da enquete volta ao `CONNECTED`.
    func publicarEnqueteNoServidor() {
        serverService.publishPoll(enquetes.atual?.snapshotParaConexao)
    }

    /// Voto de um participante: as regras são do manager. Quem votou recebe o total na hora; a turma
    /// que já votou, no máximo uma vez por segundo, sempre com o último total.
    func receberVoto(clientId: String, pollId: String, options: [String]) {
        guard let pessoa = ledger.pessoaId(clientId: clientId),
              let nome = ledger.resumo(clientId: clientId)?.nome, !nome.isEmpty else { return }
        switch enquetes.votar(pessoaId: pessoa, nome: nome, enqueteId: pollId, opcoes: options) {
        case .success(let e):
            let id = e.id
            let agora = espacadorDeResultados.pedir { [weak self] in self?.espalharResultado(enqueteId: id) }
            if !agora { enviarResultado("POLL_RESULT", e, a: clientId) }
        case .failure(let motivo):
            // O navegador estava defasado (enquete já encerrada ou trocada): devolve o estado certo.
            enviarEstadoDaEnquete(a: clientId, reenviarAbertura: motivo == .enqueteDiferente)
        }
    }

    /// Totais atuais a toda conexão de quem já votou. O(C) conexões.
    private func espalharResultado(enqueteId: String) {
        guard let e = enquetes.atual, e.aberta, e.id == enqueteId else { return }
        for c in clientManager.identifiedClients where ledger.pessoaId(clientId: c.id).map({ e.votos[$0] != nil }) == true {
            enviarResultado("POLL_RESULT", e, a: c.id)
        }
    }

    /// O que a conexão precisa saber agora: o resultado se a enquete já encerrou; se o voto veio de uma
    /// enquete trocada, a abertura certa. Nunca o voto de ninguém: o navegador guarda o seu e o reenvia.
    func enviarEstadoDaEnquete(a clientId: String, reenviarAbertura: Bool = false) {
        guard let e = enquetes.atual else { return }
        if !e.aberta { enviarResultado("POLL_CLOSED", e, a: clientId); return }
        if reenviarAbertura { serverService.sendPollMessage(type: "POLL_OPENED", payload: e.payloadDeAbertura, toClient: clientId) }
    }

    /// Resultado final a cada participante identificado.
    private func enviarEncerramento(_ e: Enquete) {
        for c in clientManager.identifiedClients { enviarResultado("POLL_CLOSED", e, a: c.id) }
    }

    private func enviarResultado(_ tipo: String, _ e: Enquete, a clientId: String) {
        serverService.sendPollMessage(type: tipo, payload: e.payloadDeResultado, toClient: clientId)
    }
}
