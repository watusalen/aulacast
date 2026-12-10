import Foundation

/// Por que uma enquete não pôde ser aberta (texto já pronto para o formulário).
public enum ErroDaEnquete: Error, Equatable {
    case semPergunta, perguntaLonga, poucasOpcoes, muitasOpcoes, opcaoLonga, opcoesRepetidas, muitasAbertas

    public var mensagem: String {
        switch self {
        case .semPergunta: return "Escreva a pergunta"
        case .perguntaLonga: return "A pergunta pode ter até \(EnqueteManagerService.maxPergunta) caracteres"
        case .poucasOpcoes: return "Preencha pelo menos \(EnqueteManagerService.minOpcoes) opções"
        case .muitasOpcoes: return "Use no máximo \(EnqueteManagerService.maxOpcoes) opções"
        case .opcaoLonga: return "Cada opção pode ter até \(EnqueteManagerService.maxOpcao) caracteres"
        case .opcoesRepetidas: return "As opções precisam ser diferentes"
        case .muitasAbertas: return "Já há \(EnqueteManagerService.maxAbertas) enquetes abertas. Encerre uma para abrir outra"
        }
    }
}

/// Voto recusado. O servidor nunca confia no navegador: tudo isto é conferido aqui.
public enum VotoRecusado: Error, Equatable {
    case semEnqueteAberta, enqueteDiferente, opcaoInvalida, quantidadeInvalida
}

/// Estado e regras das enquetes (ADR-011), sem rede: abrir (várias ao mesmo tempo; abrir uma não
/// encerra as outras), votar (um voto por pessoa em cada enquete, trocável até encerrar), encerrar e
/// guardar o histórico da transmissão.
/// Sem trava: só o ViewModel (MainActor) o usa, como o `ChatManagerService`.
public final class EnqueteManagerService: ObservableObject {
    public static let maxPergunta = 140
    public static let maxOpcao = 60
    public static let minOpcoes = 2
    public static let maxOpcoes = 6

    /// Todas as enquetes desta sessão (abertas e encerradas), da mais nova para a mais antiga (cards do
    /// painel). Diferente do `historico`, não zera ao salvar o CSV. No máximo `maxRealizadas`; só vive em memória.
    @Published public private(set) var realizadas: [Enquete] = []
    public static let maxRealizadas = 50
    /// Quantas podem estar abertas ao mesmo tempo (as de 50 realizadas nunca empurram uma aberta para fora).
    public static let maxAbertas = 5

    /// A enquete mais recente: aberta, ou a encerrada mais recente.
    public var atual: Enquete? { realizadas.first }
    /// As abertas agora, da mais nova para a mais antiga.
    public var abertas: [Enquete] { realizadas.filter(\.aberta) }
    /// O que o `CONNECTED` leva a quem entra: as abertas; sem nenhuma, só a última encerrada (todos veem o resultado).
    public var paraConexao: [Enquete] {
        let a = abertas
        return a.isEmpty ? (atual.map { [$0] } ?? []) : a
    }
    /// Todas as enquetes ainda não salvas em CSV, na ordem em que foram abertas.
    public private(set) var historico: [Enquete] = []

    /// Segue as fusões da lista de presença (pessoa A virou B). Padrão: nenhuma fusão.
    public var resolverId: (String) -> String

    public init(resolverId: @escaping (String) -> String = { $0 }) { self.resolverId = resolverId }

    public var temEnqueteAberta: Bool { realizadas.contains { $0.aberta } }

    /// Abre uma enquete. As que já estavam abertas continuam abertas.
    public func abrir(pergunta: String, opcoes: [String], multipla: Bool, anonima: Bool,
                      id: String = UUID().uuidString) -> Result<Enquete, ErroDaEnquete> {
        let texto = pergunta.trimmingCharacters(in: .whitespacesAndNewlines)
        let itens = opcoes.map { $0.trimmingCharacters(in: .whitespacesAndNewlines) }.filter { !$0.isEmpty }
        if texto.isEmpty { return .failure(.semPergunta) }
        if texto.count > Self.maxPergunta { return .failure(.perguntaLonga) }
        if itens.count < Self.minOpcoes { return .failure(.poucasOpcoes) }
        if itens.count > Self.maxOpcoes { return .failure(.muitasOpcoes) }
        if itens.contains(where: { $0.count > Self.maxOpcao }) { return .failure(.opcaoLonga) }
        if Set(itens.map { $0.lowercased() }).count != itens.count { return .failure(.opcoesRepetidas) }

        if abertas.count >= Self.maxAbertas { return .failure(.muitasAbertas) }
        let nova = Enquete(id: id, pergunta: texto,
                           opcoes: itens.enumerated().map { OpcaoDaEnquete(id: "o\($0.offset)", texto: $0.element) },
                           multipla: multipla, anonima: anonima)
        guardar(nova)
        historico.append(nova)
        return .success(nova)
    }

    /// Registra (ou troca) o voto da pessoa. Quem chama garante que ela está identificada.
    public func votar(pessoaId: String, nome: String, enqueteId: String, opcoes ids: [String]) -> Result<Enquete, VotoRecusado> {
        guard var e = realizadas.first(where: { $0.id == enqueteId }) else { return .failure(.enqueteDiferente) }
        guard e.aberta else { return .failure(.semEnqueteAberta) }
        let validas = Set(e.opcoes.map(\.id))
        guard ids.allSatisfy(validas.contains) else { return .failure(.opcaoInvalida) }
        guard Set(ids).count == ids.count,
              e.multipla ? (1...e.opcoes.count).contains(ids.count) : ids.count == 1
        else { return .failure(.quantidadeInvalida) }
        consolidar(&e)
        e.votos[pessoaId] = ids
        e.ordem[pessoaId] = (e.ordem.values.max() ?? 0) + 1
        if e.anonima { e.nomes = [:] } else { e.nomes[pessoaId] = nome }
        guardar(e)
        return .success(e)
    }

    /// Encerra a enquete `id` (se estiver aberta) e a devolve já encerrada.
    @discardableResult
    public func encerrar(id: String) -> Enquete? {
        guard var e = realizadas.first(where: { $0.id == id }), e.aberta else { return nil }
        consolidar(&e)
        e.estado = .encerrada
        e.encerradaEm = Date()
        guardar(e)
        return e
    }

    /// Encerra todas as abertas (fim da transmissão, sala fechada) e as devolve encerradas, da mais antiga para a mais nova.
    @discardableResult
    public func encerrarTodas() -> [Enquete] {
        abertas.reversed().compactMap { encerrar(id: $0.id) }
    }

    /// Chamar depois de uma fusão na lista de presença: o voto de quem foi fundido passa à pessoa que ficou.
    public func consolidarVotos() {
        for original in abertas {
            var e = original
            consolidar(&e)
            if e != original { guardar(e) }
        }
    }

    /// Reata votos de ids fundidos (`resolverId`); se as duas pessoas já tinham votado, vale o mais recente. O(V).
    private func consolidar(_ e: inout Enquete) {
        for velho in Array(e.votos.keys) {
            let novo = resolverId(velho)
            guard novo != velho, let voto = e.votos.removeValue(forKey: velho) else { continue }
            let ordem = e.ordem.removeValue(forKey: velho) ?? 0
            let nome = e.nomes.removeValue(forKey: velho)
            if e.votos[novo] == nil || (e.ordem[novo] ?? 0) < ordem {
                e.votos[novo] = voto
                e.ordem[novo] = ordem
                if let nome { e.nomes[novo] = nome }
            }
        }
    }

    /// Entrega as enquetes da transmissão para o CSV e zera o histórico (as enquetes continuam no painel).
    public func retirarParaSalvar() -> [Enquete] {
        defer { historico = [] }
        return historico
    }

    /// Troca a enquete na lista pelo id (voto, encerramento) ou a põe no topo (aberta agora), e a replica no
    /// histórico. O(R), R ≤ 50.
    private func guardar(_ e: Enquete) {
        if let i = realizadas.firstIndex(where: { $0.id == e.id }) {
            realizadas[i] = e
        } else {
            realizadas.insert(e, at: 0)
            if realizadas.count > Self.maxRealizadas, let i = realizadas.lastIndex(where: { !$0.aberta }) { realizadas.remove(at: i) }
        }
        if let i = historico.lastIndex(where: { $0.id == e.id }) { historico[i] = e }
    }
}

/// No máximo um envio por `intervalo`, com envio final garantido: o último pedido sempre sai (ADR-011).
/// Segura o vaivém de `POLL_RESULT` quando a turma vota ao mesmo tempo. Relógio e agendamento
/// são injetáveis para os testes. Só do MainActor.
public final class EspacadorDeEnvio {
    public let intervalo: TimeInterval
    public var agora: () -> Date = Date.init
    public var agendar: (TimeInterval, @escaping () -> Void) -> Void = { espera, acao in
        DispatchQueue.main.asyncAfter(deadline: .now() + espera, execute: acao)
    }
    private var ultimo = Date.distantPast
    private var pendente: (() -> Void)?
    private var aguardando = false

    public init(intervalo: TimeInterval = 1) { self.intervalo = intervalo }

    /// Executa já se passou o intervalo; senão guarda o pedido (só o último) para depois dele.
    /// Devolve `true` se executou na hora.
    @discardableResult
    public func pedir(_ acao: @escaping () -> Void) -> Bool {
        let passou = agora().timeIntervalSince(ultimo)
        if passou >= intervalo, !aguardando { ultimo = agora(); acao(); return true }
        pendente = acao
        guard !aguardando else { return false }
        aguardando = true
        agendar(max(0, intervalo - passou)) { [weak self] in self?.disparar() }
        return false
    }

    /// Descarta o pedido pendente e libera o próximo envio na hora (enquete encerrada ou nova).
    public func reiniciar() {
        pendente = nil
        ultimo = .distantPast
    }

    private func disparar() {
        aguardando = false
        ultimo = agora()
        let acao = pendente
        pendente = nil
        acao?()
    }
}
