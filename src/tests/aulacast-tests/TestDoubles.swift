import Foundation
import CoreMedia
import AulaCastCore

/// Dublês mínimos para montar um MainViewModel sem tocar em captura de tela nem em rede.
/// Servem para testar a ligação entre as camadas — é justamente numa dessas emendas que
/// o id do aluno se perdia e a mão levantada sumia sem erro nenhum.

/// Simula a permissão de Gravação de Tela, que numa máquina real depende de um clique
/// do usuário nos Ajustes do Sistema e não pode ser exercitada por teste automatizado.
final class FakePermission: ScreenRecordingPermissionProtocol {
    var concedida: Bool
    private(set) var pedidosFeitos = 0

    init(concedida: Bool) { self.concedida = concedida }

    var probeOk = false
    func probe() async -> Bool { probeOk }
    func isGranted() -> Bool { concedida }
    func request() { pedidosFeitos += 1 }
}

final class FakeCaptureService: ScreenCaptureProtocol {
    @Published var availableSources: [DisplaySource] = []
    @Published var selectedSource: DisplaySource?
    @Published var isRecording: Bool = false
    @Published var errorMessage: String?
    @Published var resolution: VideoResolution = .p1080
    @Published var frameRate: Int = 30
    @Published var hiddenBundleIDs: Set<String> = []
    @Published var mostrarOAulaCast: Bool = false

    weak var frameReceiver: FrameReceiverProtocol?
    weak var lifecycleObserver: CaptureLifecycleObserverProtocol?

    /// Reproduz a captura que não sobe — o caso real é a permissão negada, em que o
    /// ScreenCaptureKit falha e o `isRecording` permanece falso.
    var falhaAoIniciar = false

    /// Quantas vezes a captura foi pedida, e quanto cada pedido demora — o ScreenCaptureKit
    /// real leva centenas de ms, que é a janela em que um duplo clique criava dois streams.
    private(set) var inicios = 0
    var atrasoAoIniciar: UInt64 = 0

    func fetchAvailableSources() async {}

    func startCapture() async {
        inicios += 1
        if atrasoAoIniciar > 0 {
            try? await Task.sleep(nanoseconds: atrasoAoIniciar)
        }
        if falhaAoIniciar {
            errorMessage = "Falha ao iniciar captura: permissão negada."
            return
        }
        isRecording = true
    }

    func stopCapture() async { isRecording = false }
}

final class FakeEncoder: VideoEncoderProtocol {
    weak var outputReceiver: EncodedFrameReceiverProtocol?
    func encode(sampleBuffer: CMSampleBuffer) {}
}

final class FakeAdvertiser: ServiceAdvertiserProtocol {
    private(set) var isAdvertising = false
    func startAdvertising() { isAdvertising = true }
    func stopAdvertising() { isAdvertising = false }
}

final class FakeHostname: HostnameAdvertisingProtocol {
    var onHostnameChange: ((String?) -> Void)?
    private(set) var ip: String?
    func start(ip: String) { self.ip = ip }
    func stop() { ip = nil }
    /// Simula o sistema confirmando (ou perdendo) o nome.
    func confirmar(_ nome: String?) { onHostnameChange?(nome) }
}

final class FakeServer: NetworkServerProtocol {
    var isRunning: Bool = false
    var port: UInt16 = 8080
    var localIPAddress: String = "192.168.1.10"
    var isChatEnabled: Bool = true
    var isStudentChatVisibleToClass: Bool = false

    weak var chatObserver: ChatObserverProtocol?
    weak var clientObserver: ClientObserverProtocol?
    weak var presenceObserver: StudentPresenceObserverProtocol?
    weak var handRaiseObserver: HandRaiseObserverProtocol?
    weak var pollObserver: PollObserverProtocol?
    var onFailure: ((String) -> Void)?
    var onVideoViewerNeedsKeyFrame: (() -> Void)?

    /// Quadros entregues aos alunos, para conferir que a pausa de fato os segura.
    private(set) var quadrosEnviados = 0

    /// Fragmentos fMP4 entregues aos alunos, para conferir o mesmo portão de pausa do MJPEG.
    private(set) var fragmentosEnviados: [(data: Data, isInitSegment: Bool, isKeyFrame: Bool)] = []

    /// Reproduz a queda assíncrona do servidor real (porta ocupada, por exemplo).
    func simularFalha(_ mensagem: String) {
        isRunning = false
        onFailure?(mensagem)
    }

    /// Mensagens de controle enviadas aos alunos, para inspeção nos testes.
    private(set) var controlMessages: [(type: String, payload: [String: String]?)] = []

    /// Quantas vezes o servidor foi ligado/parado e quantas transmissões foram encerradas
    /// com ele no ar (sala de espera: parar a transmissão não para o servidor).
    private(set) var inicios = 0
    private(set) var paradas = 0
    private(set) var transmissoesEncerradas = 0
    /// Reproduz a porta ocupada ao ligar.
    var falhaAoIniciar = false
    struct PortaOcupada: Error {}

    func start() throws {
        if falhaAoIniciar { throw PortaOcupada() }
        guard !isRunning else { return }
        isRunning = true
        inicios += 1
    }
    func stop() { isRunning = false; paradas += 1 }
    func encerrarTransmissao() { transmissoesEncerradas += 1 }
    /// Chamado a cada `reabrirSessaoDeMetricas`, para os testes conferirem o que já valia nesse instante.
    var aoReabrirMetricas: (() -> Void)?
    func reabrirSessaoDeMetricas() { aoReabrirMetricas?() }
    func broadcastFrame(_ jpegData: Data) { quadrosEnviados += 1 }
    func broadcastVideoFragment(_ data: Data, isInitSegment: Bool, isKeyFrame: Bool) {
        fragmentosEnviados.append((data: data, isInitSegment: isInitSegment, isKeyFrame: isKeyFrame))
    }

    /// Última lista de arquivos entregue ao servidor.
    private(set) var arquivosCompartilhados: [SharedFile] = []
    func updateSharedFiles(_ files: [SharedFile]) { arquivosCompartilhados = files }
    var onFileDownloadUpdate: ((FileDownloadStats) -> Void)?
    func broadcastChatMessage(_ message: ChatMessage) {}

    /// Alunos cuja mão o professor abaixou, na ordem, para conferir o HAND_LOWERED.
    private(set) var maosAbaixadas: [String] = []
    func lowerHand(clientId: String) { maosAbaixadas.append(clientId) }

    /// Enquete (ADR-011): o último retrato publicado e cada mensagem `POLL_*` enviada, na ordem.
    private(set) var retratoDaEnquete: [String: Any]?
    var mensagensDeEnquete: [(type: String, payload: [String: Any], clientId: String?)] = []
    func publishPoll(_ snapshot: [String: Any]?) { retratoDaEnquete = snapshot }
    func sendPollMessage(type: String, payload: [String: Any], toClient clientId: String?) {
        mensagensDeEnquete.append((type, payload, clientId))
    }

    /// Cada fixação (texto) e desafixação (`nil`) pedida ao servidor, na ordem.
    private(set) var fixacoes: [String?] = []
    func updatePinnedMessage(_ text: String?) { fixacoes.append(text) }
    func broadcastControlMessage(type: String, payload: [String: String]?) {
        controlMessages.append((type: type, payload: payload))
    }

    /// Eventos do arquivo de métricas e o provedor de configuração entregue pelo view model.
    private(set) var eventosDeSessao: [(tipo: String, dados: [String: Any])] = []
    var provedorDeConfiguracao: (() -> ConfigDeCaptura)?
    func registrarEventoDeSessao(_ tipo: String, _ dados: [String: Any]) { eventosDeSessao.append((tipo, dados)) }
    func configurarSessaoDeMetricas(contexto: [String: Any], tempos: (() -> [String: [String: Any]])?, configuracao: (() -> ConfigDeCaptura)?) {
        provedorDeConfiguracao = configuracao
    }
}

/// Registra as chamadas de proteção contra o App Nap, para os testes verificarem
/// que ela é ligada ao transmitir e liberada em todos os caminhos de encerramento.
final class FakeSystemActivity: SystemActivityProtocol {
    private(set) var inicios = 0
    private(set) var fins = 0
    private(set) var ultimaRazao: String?

    var isHoldingActivity: Bool { inicios > fins }

    /// Pedir de novo com a proteção já segurada não faz nada, e soltar sem ter nada
    /// segurado também não — é o contrato do SystemActivityService real, que guarda um
    /// único token. Sem espelhar isso aqui, o dublê contaria chamadas que o sistema
    /// operacional ignora e os testes passariam a medir a coisa errada.
    func beginTransmission(reason: String) {
        ultimaRazao = reason
        guard !isHoldingActivity else { return }
        inicios += 1
    }

    func endTransmission() {
        guard isHoldingActivity else { return }
        fins += 1
    }
}
