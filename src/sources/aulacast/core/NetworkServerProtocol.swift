import Foundation
import Network

/// Abstração para servidores de rede e transmissão (DIP).
public protocol NetworkServerProtocol: AnyObject {
    var isRunning: Bool { get }
    var port: UInt16 { get }
    var localIPAddress: String { get }
    var isChatEnabled: Bool { get set }
    /// Desligado por padrão: mensagem de aluno continua privada com o professor. Ligado,
    /// `broadcastChatMessage` também manda a mensagem do aluno para toda a turma.
    var isStudentChatVisibleToClass: Bool { get set }

    var chatObserver: ChatObserverProtocol? { get set }
    var presenceObserver: StudentPresenceObserverProtocol? { get set }
    var handRaiseObserver: HandRaiseObserverProtocol? { get set }
    /// Votos das enquetes (`POLL_VOTE`, ADR-011).
    var pollObserver: PollObserverProtocol? { get set }
    var clientObserver: ClientObserverProtocol? { get set }
    /// Jogadas do 21 (`GAME_*`, ADR-013).
    var gameObserver: GameObserverProtocol? { get set }

    /// Chamado quando o servidor cai depois de `start()` ter voltado sem erro (a porta já
    /// estava em uso, por exemplo: essa falha só chega de forma assíncrona).
    var onFailure: ((String) -> Void)? { get set }

    func start() throws
    func stop()
    func broadcastFrame(_ jpegData: Data)
    /// Encaminha um fragmento fMP4 (H.264) para a rota `/stream.mp4` — ver `MP4StreamerService`.
    func broadcastVideoFragment(_ data: Data, isInitSegment: Bool, isKeyFrame: Bool)
    func broadcastChatMessage(_ message: ChatMessage)
    func broadcastControlMessage(type: String, payload: [String: String]?)
    /// Troca a lista de arquivos que a turma pode baixar e avisa quem está conectado.
    func updateSharedFiles(_ files: [SharedFile])
    /// O professor abaixou a mão de um aluno: avisa só aquele aluno (`HAND_LOWERED`).
    func lowerHand(clientId: String)
    /// Fixa (ou, com `nil`, desafixa) a mensagem do topo do chat da turma e avisa quem está
    /// conectado (`CHAT_PINNED`). Quem entrar depois a recebe no `CONNECTED`.
    func updatePinnedMessage(_ text: String?)
    /// Avisado quando um download de arquivo compartilhado começa ou termina.
    var onFileDownloadUpdate: ((FileDownloadStats) -> Void)? { get set }
    /// Um aluno novo abriu `/stream.mp4` (ou uma conexão precisou re-sincronizar): quem
    /// codifica H.264 deve forçar um quadro-chave no próximo quadro, para ele não ficar sem
    /// imagem até o próximo quadro-chave "de rotina".
    var onVideoViewerNeedsKeyFrame: (() -> Void)? { get set }
    /// Só depuração (arquivo de métricas): define o que o `inicio` da sessão traz da captura
    /// (resolução, fps, fonte...) e de onde tirar os tempos por aluno para o `fim`. Chamar antes de `start()`.
    func configurarSessaoDeMetricas(contexto: [String: Any], tempos: (() -> [String: [String: Any]])?, configuracao: (() -> ConfigDeCaptura)?)
    /// Só depuração: escreve uma linha de evento no arquivo de métricas (sem efeito se desligado).
    func registrarEventoDeSessao(_ tipo: String, _ dados: [String: Any])
    /// Fecha o arquivo de métricas atual (com os tempos por aluno) e abre outro com o contexto
    /// de `configurarSessaoDeMetricas`. Sem efeito com o servidor parado.
    func reabrirSessaoDeMetricas()
    /// Fim de uma transmissão com o servidor (a sala) ainda aberto: fecha o arquivo de métricas
    /// da transmissão e solta o vídeo (quadro e conexões de vídeo), sem desconectar ninguém.
    func encerrarTransmissao()
    /// Enquete (ADR-011): guarda o retrato que vai no `CONNECTED` de quem entra (`nil` = sem enquete).
    func publishPoll(_ snapshot: [String: Any]?)
    /// Enquete (ADR-011): várias podem estar abertas; o `CONNECTED` leva a lista (`polls`) e a mais nova em `poll`.
    func publishPolls(_ snapshots: [[String: Any]])
    /// Enquete (ADR-011): manda `POLL_OPENED`/`POLL_RESULT`/`POLL_CLOSED` a uma conexão (`clientId`) ou, com `nil`, a todas.
    func sendPollMessage(type: String, payload: [String: Any], toClient clientId: String?)
    /// Jogo (ADR-013): manda `GAME_STATE` a uma conexão (`clientId`) ou, com `nil`, a todas.
    func sendGameMessage(type: String, payload: [String: Any], toClient clientId: String?)
    /// Envio de arquivos dos participantes (ADR-013): liga/desliga, teto por arquivo e pasta de destino.
    /// Avisa `UPLOAD_CONFIG` a quem está conectado; quem entra depois recebe no `CONNECTED`.
    func configurarRecebimento(ligado: Bool, limiteBytes: Int64, pasta: URL)
    /// Avisado quando um arquivo de participante termina de ser gravado (fora da thread principal).
    var onArquivoRecebido: ((ArquivoRecebido) -> Void)? { get set }
    /// Avisado a cada avanço de um envio de participante e quando ele termina.
    var onEnvioEmAndamento: ((EnvioEmAndamento) -> Void)? { get set }
}

public extension NetworkServerProtocol {
    func configurarSessaoDeMetricas(contexto: [String: Any], tempos: (() -> [String: [String: Any]])?, configuracao: (() -> ConfigDeCaptura)?) {}
    func registrarEventoDeSessao(_ tipo: String, _ dados: [String: Any]) {}
    func reabrirSessaoDeMetricas() {}
    func encerrarTransmissao() {}
    func publishPoll(_ snapshot: [String: Any]?) {}
    func publishPolls(_ snapshots: [[String: Any]]) { publishPoll(snapshots.first) }
    func sendPollMessage(type: String, payload: [String: Any], toClient clientId: String?) {}
    func sendGameMessage(type: String, payload: [String: Any], toClient clientId: String?) {}
    var gameObserver: GameObserverProtocol? { get { nil } set {} }
    func configurarRecebimento(ligado: Bool, limiteBytes: Int64, pasta: URL) {}
    var onArquivoRecebido: ((ArquivoRecebido) -> Void)? { get { nil } set {} }
    var onEnvioEmAndamento: ((EnvioEmAndamento) -> Void)? { get { nil } set {} }
}

/// Servidor capaz de anunciar a si mesmo via Bonjour, na própria porta.
public protocol BonjourHostProtocol: AnyObject {
    /// Liga (ou, com `nil`, desliga) o anúncio. Vale também para o servidor ainda parado:
    /// o anúncio sobe junto com ele.
    func definirAnuncio(_ servico: NWListener.Service?)
}

/// Abstração para registradores de serviço Bonjour/mDNS (DIP).
public protocol ServiceAdvertiserProtocol: AnyObject {
    func startAdvertising()
    func stopAdvertising()
}