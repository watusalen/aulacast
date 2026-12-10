import Foundation

/// Enquetes (ADR-011): liga o `EnqueteManagerService` à rede (mensagens `POLL_*`) e à tela.
/// Nada daqui toca em captura, codificador ou streamers.
extension MainViewModel {
    /// Abre uma enquete. Devolve o erro de validação (para o formulário) ou `nil` se abriu.
    /// As que já estavam abertas continuam abertas: cada uma tem os próprios votos e o próprio encerramento.
    @discardableResult
    public func abrirEnquete(pergunta: String, opcoes: [String], multipla: Bool, anonima: Bool) -> ErroDaEnquete? {
        switch enquetes.abrir(pergunta: pergunta, opcoes: opcoes, multipla: multipla, anonima: anonima) {
        case .failure(let erro):
            return erro
        case .success(let aberta):
            recadoDaEnquete = nil
            publicarEnqueteNoServidor()
            serverService.sendPollMessage(type: "POLL_OPENED", payload: aberta.payloadDeAbertura, toClient: nil)
            return nil
        }
    }

    /// Encerra uma enquete (as outras seguem abertas). Sem `id`, a mais nova aberta.
    public func encerrarEnquete(id: String? = nil) {
        guard let alvo = id ?? enquetes.abertas.first?.id, let e = enquetes.encerrar(id: alvo) else { return }
        recadoDaEnquete = nil
        enviarEncerramento(e)
        publicarEnqueteNoServidor()
    }

    /// Fim da transmissão (parar ou a captura cair): encerra a enquete aberta e entrega as da
    /// transmissão para o CSV. A pausa não passa por aqui.
    func encerrarEnquetesDaTransmissao() -> [Enquete] {
        for e in enquetes.encerrarTodas() { enviarEncerramento(e) }
        recadoDaEnquete = nil
        publicarEnqueteNoServidor()
        return enquetes.retirarParaSalvar()
    }

    /// Uma transmissão começa: a enquete aberta na sala de espera CONTINUA aberta (os votos e o retrato do
    /// `CONNECTED` ficam). Devolve os ids das pessoas que o `ledger.reset()` precisa preservar para ela
    /// seguir valendo: quem votou e quem faltou, ainda que já tenham saído (sem isso, quem saiu e voltasse
    /// ganharia id novo e poderia votar de novo). Sem enquete aberta, o retrato do `CONNECTED` é limpo
    /// para quem entrar não receber o resultado da aula anterior; as encerradas seguem no histórico (CSV).
    func prepararEnquetesParaNovaTransmissao() -> Set<String> {
        let abertas = enquetes.abertas
        guard !abertas.isEmpty else {
            serverService.publishPolls([])
            return []
        }
        let todos = ledger.todos()
        return abertas.reduce(into: Set<String>()) { ids, e in
            ids.formUnion(e.votos.keys)
            ids.formUnion(e.turma(entre: todos).naoVotaram.map(\.pessoaId))
        }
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
        serverService.publishPolls(enquetes.paraConexao.map(\.snapshotParaConexao))
    }

    /// Voto de um participante: as regras são do manager. Quem votou recebe o total na hora; a turma
    /// que já votou, no máximo uma vez por segundo, sempre com o último total.
    func receberVoto(clientId: String, pollId: String, options: [String]) {
        guard let pessoa = ledger.pessoaId(clientId: clientId),
              let nome = ledger.resumo(clientId: clientId)?.nome, !nome.isEmpty else { return }
        switch enquetes.votar(pessoaId: pessoa, nome: nome, enqueteId: pollId, opcoes: options) {
        case .success(let e):
            let agora = espacadorDeResultados.pedir { [weak self] in self?.espalharResultados() }
            if !agora { enviarResultado("POLL_RESULT", e, a: clientId) }
        case .failure(let motivo):
            // O navegador estava defasado: enquete encerrada devolve o resultado; desconhecida, a abertura certa.
            enviarEstadoDaEnquete(a: clientId, pollId: pollId, reenviarAbertura: motivo == .enqueteDiferente)
        }
    }

    /// Totais atuais de cada enquete aberta a toda conexão de quem já votou nela. O(E · C).
    private func espalharResultados() {
        for e in enquetes.abertas {
            for c in clientManager.identifiedClients where ledger.pessoaId(clientId: c.id).map({ e.votos[$0] != nil }) == true {
                enviarResultado("POLL_RESULT", e, a: c.id)
            }
        }
    }

    /// O que a conexão precisa saber agora: o resultado das enquetes encerradas (só a pedida, em um voto
    /// defasado; todas as encerradas da lista do `CONNECTED` ao identificar) ou, se o voto veio de uma
    /// enquete desconhecida, a abertura das abertas. Nunca o voto de ninguém: o navegador guarda o seu e o reenvia.
    func enviarEstadoDaEnquete(a clientId: String, pollId: String? = nil, reenviarAbertura: Bool = false) {
        if let pollId, let e = enquetes.realizadas.first(where: { $0.id == pollId }), !e.aberta {
            enviarResultado("POLL_CLOSED", e, a: clientId)
            return
        }
        if reenviarAbertura {
            for e in enquetes.abertas { serverService.sendPollMessage(type: "POLL_OPENED", payload: e.payloadDeAbertura, toClient: clientId) }
            return
        }
        guard pollId == nil else { return }
        for e in enquetes.paraConexao where !e.aberta { enviarResultado("POLL_CLOSED", e, a: clientId) }
    }

    /// Resultado final a cada participante identificado.
    private func enviarEncerramento(_ e: Enquete) {
        for c in clientManager.identifiedClients { enviarResultado("POLL_CLOSED", e, a: c.id) }
    }

    private func enviarResultado(_ tipo: String, _ e: Enquete, a clientId: String) {
        serverService.sendPollMessage(type: tipo, payload: e.payloadDeResultado, toClient: clientId)
    }
}
