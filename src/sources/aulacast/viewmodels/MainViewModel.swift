import Foundation
import SwiftUI
import Combine
import CoreMedia
import AppKit
import Network

@MainActor
public final class MainViewModel: ObservableObject {
    @Published public var isStreaming: Bool = false
    @Published public var isPaused: Bool = false
    @Published public var serverURLString: String = "http://127.0.0.1:8080"

    /// O endereço como a turma digita.
    ///
    /// Enquanto a sala está aberta, mostra `<nome>:<porta>` com o nome mDNS que o
    /// `MDNSHostnameService` registrou e o sistema **confirmou** (`aulacast.local` ou, se
    /// outro professor já o usa na rede, `aulacast-2.local` etc.) — funciona em
    /// Chrome/Edge/Safari sem nenhuma configuração. Antes da sessão abrir, ou enquanto
    /// nenhum nome estiver confirmado, mostra o IP numérico: ele nunca leva a turma à aula
    /// de outro professor.
    ///
    /// O servidor tenta a porta 80 (que um app comum abre no macOS desde o 10.14, sem root) e, com ela
    /// ocupada, cai para a 8080. Na 80 o endereço é só `aulacast.local`; na 8080, `aulacast.local:8080`.
    /// (O redirecionamento por `pf`, tentado e revertido antes, não é mais necessário.)
    /// Na porta 80 o endereço dispensa o `:porta` (é a padrão do navegador).
    private var sufixoDaPorta: String { serverService.port == 80 ? "" : ":\(serverService.port)" }

    public var displayAddress: String {
        if isRoomOpen, let nome = mdnsHostname {
            return "\(nome)\(sufixoDaPorta)"
        }
        return serverURLString.replacingOccurrences(of: "http://", with: "")
    }

    @Published public var streamStartedAt: Date?
    @Published public var latestPreviewImage: NSImage?

    /// Sala de espera aberta: servidor HTTP/WebSocket, Bonjour e nome mDNS no ar (ADR-010).
    /// Sobe na abertura do app e só cai se o servidor falhar; transmitir e parar não a mexem.
    @Published public private(set) var isRoomOpen: Bool = false

    /// Há uma transmissão em andamento ou interrompida: começou e ninguém a encerrou. Não
    /// diz nada sobre o servidor (ver `isRoomOpen`).
    ///
    /// Depois que a captura cai sozinha `isStreaming` vira falso, mas o servidor e a
    /// proteção contra o sono continuam segurados de propósito. Sem este estado o painel só
    /// oferecia "Iniciar", e não havia como encerrar a sessão: o Mac nunca mais dormia e a
    /// porta seguia aberta até o app fechar.
    @Published public private(set) var isSessionOpen: Bool = false

    /// Nome `.local` confirmado pelo mDNS para esta aula, sem a porta; `nil` até confirmar.
    @Published public private(set) var mdnsHostname: String?
    /// Última configuração vista, para o arquivo de métricas registrar só o que mudou.
    fileprivate var configAnterior = ConfiguracaoDeMetricas()
    fileprivate let caixaDeConfiguracao = CaixaDeConfiguracao()

    /// Arquivos que a turma pode baixar agora, na ordem em que foram compartilhados.
    @Published public private(set) var sharedFiles: [SharedFile] = []
    /// Arquivos que os participantes enviaram ao anfitrião, do mais novo para o mais antigo (ADR-013).
    @Published public internal(set) var arquivosRecebidos: [ArquivoRecebido] = []
    /// O anfitrião aceita arquivos dos participantes (ligado por padrão, com teto de 10 MB).
    @Published public var recebimentoLigado = true { didSet { aplicarRecebimentoNoServidor() } }
    @Published public var limiteDeRecebimento: Int64 = UploadReceiverService.limitePadrao { didSet { aplicarRecebimentoNoServidor() } }
    /// Envios de participantes ainda chegando (cartões "Recebendo…").
    @Published public internal(set) var enviosEmAndamento: [EnvioEmAndamento] = []
    @Published public var recadoDosRecebidos: String?
    /// Pasta dos arquivos recebidos; os testes trocam por uma temporária.
    public var pastaDosRecebidos: URL = PastasDoApp.recebidos

    /// Downloads em andamento e concluídos de cada arquivo, pelo id.
    ///
    /// Compartilhar não envia nada: o arquivo fica no Mac e cada aluno baixa direto dele
    /// quando toca no link. Por isso o que o professor precisa ver não é uma barra de
    /// "enviando", e sim quem já baixou (a tela mostra só os concluídos).
    @Published public private(set) var fileDownloadStats: [String: FileDownloadStats] = [:]

    /// Quantas mensagens de alunos chegaram desde que o app abriu.
    ///
    /// Serve para o contador de não lidas do painel: contar pelo tamanho do histórico não
    /// funciona, porque ele guarda só as últimas 500 e para de crescer.
    @Published public private(set) var studentMessagesReceived: Int = 0

    /// Recado sobre o último compartilhamento (uma pasta escolhida, um arquivo ilegível).
    @Published public var sharedFilesNotice: String?

    /// Um início em andamento (esperando a permissão, o sistema e o ScreenCaptureKit).
    /// O botão fica desabilitado nesse meio-tempo: um duplo clique criava dois streams.
    @Published public private(set) var isStarting: Bool = false
    /// A tela já mostra tudo parado, mas a limpeza (captura, servidor, nome na rede) ainda corre:
    /// "Iniciar" fica bloqueado até ela acabar.
    @Published public private(set) var isStopping: Bool = false

    /// A pausa atual foi posta pelo app porque a janela transmitida sumiu, e não pelo
    /// professor. Só essa pausa é desfeita sozinha quando a janela volta.
    private var pausadoPorqueAJanelaSumiu = false

    /// Erro que derrubou a transmissão sozinha (monitor desconectado, permissão revogada…).
    @Published public var streamErrorMessage: String?

    /// Verdadeiro depois que o aviso do macOS já foi disparado nesta execução.
    ///
    /// Enquanto o app não reabre, `isGranted()` continua falso **mesmo depois de o professor
    /// autorizar** — a permissão não se aplica a um processo que já estava rodando. Pedir de
    /// novo a cada clique em "Iniciar Transmissão" reabria o mesmo aviso indefinidamente:
    /// era esse o looping. Uma vez pedido, o único passo que resta é reabrir o aplicativo.
    private var jaPediuPermissao = false

    /// Liga a tela que explica a permissão de Gravação de Tela.
    ///
    /// É estado do modelo, e não da view, porque quem descobre que falta permissão é a
    /// tentativa de transmitir. Antes a tela era decidida uma única vez na abertura: quem
    /// dispensasse com "Agora não" nunca mais a via, mesmo clicando em transmitir de novo.
    @Published public var needsScreenRecordingPermission: Bool = false

    /// Compartilhado com a thread de captura (que não pode tocar em estado da MainActor).
    public let streamState = StreamRuntimeState()

    /// Desligar o chat já barrava as mensagens no servidor, mas em silêncio: o aluno digitava,
    /// apertava Enter e o texto sumia sem explicação, dando a impressão de que o botão não
    /// funcionava. Avisar os alunos na hora deixa o campo inativo na tela deles.
    @Published public var isChatEnabled: Bool = true {
        didSet {
            serverService.isChatEnabled = isChatEnabled
            serverService.broadcastControlMessage(
                type: "CHAT_STATE",
                payload: ["enabled": isChatEnabled ? "true" : "false"]
            )
            registrarEventoDoChat()
        }
    }

    /// Desligado por padrão: mensagem de aluno continua só com o professor. O campo de
    /// escrever continua igual dos dois lados — o que muda é quem recebe depois, e é
    /// exatamente isso que o aviso fixo no topo do chat do aluno precisa refletir na hora,
    /// não só quando ele mandar a próxima mensagem (ou pior, nunca, se não mandar nenhuma).
    @Published public var isStudentChatVisibleToClass: Bool = false {
        didSet {
            serverService.isStudentChatVisibleToClass = isStudentChatVisibleToClass
            serverService.broadcastControlMessage(
                type: "CHAT_VISIBILITY",
                payload: ["visible": isStudentChatVisibleToClass ? "true" : "false"]
            )
            registrarEventoDoChat()
        }
    }

    public let captureService: any ScreenCaptureProtocol
    public let advertiserService: ServiceAdvertiserProtocol

    // Acessados a cada quadro pela thread de captura; ambos são imutáveis e protegidos
    // internamente por lock, então não devem exigir salto para a MainActor.
    nonisolated(unsafe) public let encoderService: VideoEncoderProtocol
    nonisolated(unsafe) public let serverService: NetworkServerProtocol

    /// Caminho H.264/fMP4 em paralelo ao MJPEG (`encoderService`), enquanto o cliente não
    /// decide sozinho qual dos dois usar — ver ADR-004. Os dois recebem o
    /// mesmo `CMSampleBuffer`; o aluno é quem escolhe a rota (`/stream` ou `/stream.mp4`), então
    /// o servidor mantém as duas alimentadas o tempo todo.
    nonisolated(unsafe) private let h264EncoderService = H264FrameEncoder()
    nonisolated(unsafe) private let fmp4Packager = FMP4Packager()

    /// Mantém a transmissão viva quando o professor troca de Mesa ou muda de aplicativo.
    public let systemActivity: SystemActivityProtocol

    public let permission: ScreenRecordingPermissionProtocol

    public let chatManager: ChatManagerService
    public let clientManager: ClientManagerService
    /// Tempo de cada aluno na aula (RF-20).
    public let ledger: AttendanceLedger

    /// Pessoa cujo perfil está aberto (`pessoaId` do ledger, não o id da conexão); `nil` com o
    /// painel fechado. Continua aberto se o aluno sair: quem já saiu ainda pode ser consultado.
    @Published public var alunoAberto: String?

    public func abrirPerfil(clientId: String) {
        if let id = ledger.pessoaId(clientId: clientId) { alunoAberto = id }
    }

    /// A lista de alunos por pessoa (uma linha por pessoa, não por conexão).
    public var linhasDosAlunos: [LinhaDoAluno] {
        agruparPorPessoa(
            clientes: clientManager.identifiedClients,
            pessoaId: { [ledger] in ledger.pessoaId(clientId: $0) },
            nomeDaPessoa: { [ledger] in ledger.resumo(pessoaId: $0)?.nome }
        )
    }

    /// Abaixa a mão de todas as conexões da pessoa.
    public func lowerHand(conexoes ids: [String]) { ids.forEach(lowerHand(clientId:)) }

    /// Abre o perfil por qualquer nome que a pessoa já usou na aula; nome desconhecido não faz nada.
    public func abrirPerfil(nome: String) {
        if let id = ledger.pessoaId(nome: nome) { alunoAberto = id }
    }

    /// Aviso não modal (snackbar) sobre a chamada salva ao encerrar a transmissão (RF-21).
    public struct AvisoDaChamada: Equatable {
        public let texto: String
        /// Arquivo para "Mostrar no Finder"; `nil` quando falhou.
        public let arquivo: URL?
    }
    /// O aviso em tela. Ao sumir, o próximo da fila (`mostrarAviso`) aparece: a lista de presença e as
    /// enquetes salvas no mesmo encerramento aparecem uma depois da outra, sem se sobrescrever.
    @Published public var avisoDaChamada: AvisoDaChamada? {
        didSet {
            if avisoDaChamada == nil, !filaDeAvisos.isEmpty { avisoDaChamada = filaDeAvisos.removeFirst() }
        }
    }
    private var filaDeAvisos: [AvisoDaChamada] = []

    /// Mostra o aviso já, ou o põe na fila se há outro em tela.
    func mostrarAviso(_ aviso: AvisoDaChamada) {
        if avisoDaChamada == nil { avisoDaChamada = aviso } else { filaDeAvisos.append(aviso) }
    }

    /// Enquetes (ADR-011): estado e regras ficam no manager; o ViewModel o liga à rede e à tela.
    public let enquetes: EnqueteManagerService
    /// Jogo de 21 da sala de espera (ADR-013).
    public let jogo = JogoManagerService()
    /// Recado do painel de enquete (a anterior foi encerrada para abrir outra).
    @Published public var recadoDaEnquete: String?
    /// Rascunho do formulário de enquete (sobrevive à troca de aba).
    @Published public var rascunhoDaEnquete = RascunhoDaEnquete()
    /// No máximo um `POLL_RESULT` por segundo para a turma toda.
    public var espacadorDeResultados = EspacadorDeEnvio(intervalo: 1)
    /// Pasta dos CSVs de enquete; os testes trocam por uma temporária.
    public var pastaDasEnquetes: URL = PastasDoApp.enquetes
    /// Pasta das chamadas; os testes trocam por uma temporária.
    public var pastaDasChamadas: URL = PastasDoApp.chamadas
    private var chamadaJaSalva = false

    /// Grava o CSV da chamada se alguém se identificou (uma vez por sessão). Nunca lança.
    @discardableResult
    public func salvarChamada(em fim: Date = Date()) -> ResultadoDaChamada {
        guard !chamadaJaSalva else { return .vazia }
        let resultado = ChamadaWriter.salvar(resumos: ledger.todos(agora: fim), fimDaSessao: fim, pasta: pastaDasChamadas)
        publicarChamada(resultado)
        return resultado
    }

    /// Fotografia dos tempos de agora (rápida), ou `nil` se não há o que salvar. O arquivo só é
    /// gravado depois, por `gravarChamada`, quando a transmissão já parou na tela.
    private func fotografiaDaChamada(em fim: Date) -> [AttendanceSummary]? {
        (isSessionOpen || isStreaming) && !chamadaJaSalva ? ledger.todos(agora: fim) : nil
    }

    /// Grava o CSV fora da thread principal e só então mostra o aviso.
    private func gravarChamada(_ resumos: [AttendanceSummary]?, fim: Date) async {
        guard let resumos else { return }
        let pasta = pastaDasChamadas
        let resultado = await Task.detached(priority: .utility) {
            ChamadaWriter.salvar(resumos: resumos, fimDaSessao: fim, pasta: pasta)
        }.value
        publicarChamada(resultado)
    }

    /// Marca a lista como salva e mostra o aviso (snackbar) correspondente ao resultado.
    private func publicarChamada(_ resultado: ResultadoDaChamada) {
        switch resultado {
        case .vazia: return
        case .salva(let arquivo, _):
            chamadaJaSalva = true
            mostrarAviso(AvisoDaChamada(texto: "Lista dos participantes salva", arquivo: arquivo))
        case .falhou:
            mostrarAviso(AvisoDaChamada(texto: "Não foi possível salvar a lista dos participantes. Verifique o espaço em disco.", arquivo: nil))
        }
    }

    /// Grava o CSV das enquetes fora da thread principal e só então mostra o aviso (depois do da chamada).
    func gravarEnquetes(_ lista: [Enquete], fim: Date) async {
        guard !lista.isEmpty else { return }
        let pasta = pastaDasEnquetes
        let resultado = await Task.detached(priority: .utility) {
            EnqueteWriter.salvar(enquetes: lista, fimDaSessao: fim, pasta: pasta)
        }.value
        switch resultado {
        case .vazia: return
        case .salvas(let arquivo, let n): mostrarAviso(AvisoDaChamada(texto: "Enquetes salvas (\(n))", arquivo: arquivo))
        case .falhou: mostrarAviso(AvisoDaChamada(texto: "Não foi possível salvar as enquetes. Verifique o espaço em disco.", arquivo: nil))
        }
    }

    var cancellables = Set<AnyCancellable>()

    /// Registra `aulacast.local` na rede enquanto a sala está aberta.
    private let mdnsService: HostnameAdvertisingProtocol
    /// IP para o qual o nome `.local` foi registrado; `nil` fora da sessão.
    private var ipDoNome: String?


    /// Avisa quando a rede muda (trocar de Wi-Fi, plugar cabo, o roteador renovar o IP).
    ///
    /// Sem isto o endereço no painel só era recalculado ao iniciar a transmissão. O professor
    /// que abrisse o aplicativo em casa e chegasse na escola veria o endereço de casa na tela.
    private let monitorDeRede = NWPathMonitor()
    private let filaDoMonitor = DispatchQueue(label: "br.com.ifpi.aulacast.rede")

    public init(
        captureService: any ScreenCaptureProtocol = ScreenCaptureService(),
        encoderService: VideoEncoderProtocol = MJPEGFrameEncoder(),
        serverService: NetworkServerProtocol = NetworkListenerService(port: 80, fallbackPort: 8080, webAssetsPath: WebAssetsPathResolver.resolve()),
        // O anúncio Bonjour sai do próprio servidor, na porta dele: não há uma segunda
        // porta para manter em sincronia.
        advertiserService: ServiceAdvertiserProtocol? = nil,
        systemActivity: SystemActivityProtocol = SystemActivityService(),
        permission: ScreenRecordingPermissionProtocol = ScreenRecordingPermissionService(),
        hostnameService: HostnameAdvertisingProtocol = MDNSHostnameService(),
        chatManager: ChatManagerService = ChatManagerService(),
        clientManager: ClientManagerService = ClientManagerService(),
        ledger: AttendanceLedger = AttendanceLedger(),
        enquetes: EnqueteManagerService = EnqueteManagerService()
    ) {
        self.captureService = captureService
        self.encoderService = encoderService
        self.serverService = serverService
        self.advertiserService = advertiserService
            ?? (serverService as? BonjourHostProtocol).map { BonjourAdvertiserService(servidor: $0) }
            ?? SemAnuncioService()
        self.systemActivity = systemActivity
        self.permission = permission
        self.mdnsService = hostnameService
        self.chatManager = chatManager
        self.clientManager = clientManager
        self.ledger = ledger
        self.enquetes = enquetes
        enquetes.resolverId = { [ledger] in ledger.idAtual($0) }
        ligarJogo()
        ligarRecebimento()

        // Encadeia objectWillChange dos sub-managers para que a UI reaja a mudancas internas
        chatManager.objectWillChange
            .receive(on: RunLoop.main)
            .sink { [weak self] _ in self?.objectWillChange.send() }
            .store(in: &cancellables)

        clientManager.objectWillChange
            .receive(on: RunLoop.main)
            .sink { [weak self] _ in self?.objectWillChange.send() }
            .store(in: &cancellables)

        enquetes.objectWillChange
            .receive(on: RunLoop.main)
            .sink { [weak self] _ in self?.objectWillChange.send() }
            .store(in: &cancellables)

        // Conexao de pipelines via protocolos
        self.captureService.frameReceiver = self
        self.captureService.lifecycleObserver = self
        self.encoderService.outputReceiver = self
        self.h264EncoderService.h264OutputReceiver = self.fmp4Packager
        self.h264EncoderService.framesPerSecond = captureService.frameRate
        self.fmp4Packager.outputReceiver = self
        self.serverService.onVideoViewerNeedsKeyFrame = { [weak self] in
            self?.h264EncoderService.forceNextKeyFrame()
        }
        self.serverService.chatObserver = self
        self.serverService.presenceObserver = self
        self.serverService.clientObserver = self
        self.serverService.handRaiseObserver = self
        self.serverService.pollObserver = self
        self.serverService.gameObserver = self
        self.serverService.isChatEnabled = self.isChatEnabled
        self.serverService.isStudentChatVisibleToClass = self.isStudentChatVisibleToClass
        self.mdnsService.onHostnameChange = { [weak self] nome in
            Task { @MainActor in
                self?.registrarEventoDoMDNS(nome)
                self?.mdnsHostname = nome
            }
        }
        observarConfiguracaoDaCaptura(captureService)
        self.serverService.onFailure = { [weak self] mensagem in
            Task { @MainActor in self?.serverDidFail(mensagem) }
        }
        self.serverService.onFileDownloadUpdate = { [weak self] estatisticas in
            Task { @MainActor in
                // Um download que termina depois de o arquivo sair da lista não o traz de volta.
                guard let self, self.sharedFiles.contains(where: { $0.id == estatisticas.fileId }) else { return }
                self.fileDownloadStats[estatisticas.fileId] = estatisticas
            }
        }

        self.updateServerURL()

        monitorDeRede.pathUpdateHandler = { [weak self] _ in
            Task { @MainActor in self?.updateServerURL() }
        }
        monitorDeRede.start(queue: filaDoMonitor)

        // Ao voltar dos Ajustes do Sistema, confere de novo sem exigir outro clique.
        observadorDeAtivacao = NotificationCenter.default.addObserver(
            forName: NSApplication.didBecomeActiveNotification, object: nil, queue: .main
        ) { [weak self] _ in
            Task { @MainActor in await self?.reverificarPermissao() }
        }
    }

    private var observadorDeAtivacao: NSObjectProtocol?

    /// Se o banner de permissão está de pé e a permissão já vale (preflight ou captura real),
    /// limpa banner e mensagem. Devolve se está liberada.
    @discardableResult
    public func reverificarPermissao() async -> Bool {
        guard needsScreenRecordingPermission else { return true }
        let liberada = permission.isGranted() ? true : await permission.probe()
        if liberada { liberarPermissao() }
        return liberada
    }

    private func liberarPermissao() {
        needsScreenRecordingPermission = false
        streamErrorMessage = nil
    }

    /// Falha ao reabrir: o app continua aberto e o professor recebe o recado no banner.
    public func avisarFalhaAoReabrir() {
        needsScreenRecordingPermission = true
        streamErrorMessage = PermissaoDeTela.mensagemFalhaAoReabrir
    }

    deinit {
        monitorDeRede.cancel()
        if let o = observadorDeAtivacao { NotificationCenter.default.removeObserver(o) }
    }

    /// Disponibiliza arquivos para a turma baixar. Qualquer tipo serve; pastas ficam de fora
    /// (o navegador baixa arquivos, não pastas — basta compactá-la antes).
    public func shareFiles(_ urls: [URL]) {
        var pulados: [String] = []
        var novos = sharedFiles
        for url in urls {
            // O macOS guarda o nome com o acento separado da letra (NFD). Mandado assim, o
            // "ó" aparece em alguns sistemas como "o" seguido de um acento solto.
            let nome = url.lastPathComponent.precomposedStringWithCanonicalMapping
            var ehPasta: ObjCBool = false
            guard FileManager.default.fileExists(atPath: url.path, isDirectory: &ehPasta), !ehPasta.boolValue,
                  FileManager.default.isReadableFile(atPath: url.path),
                  let tamanho = (try? FileManager.default.attributesOfItem(atPath: url.path))?[.size] as? NSNumber
            else {
                pulados.append(nome)
                continue
            }
            // O mesmo arquivo escolhido de novo não vira uma segunda linha na lista.
            guard !novos.contains(where: { $0.url.standardizedFileURL == url.standardizedFileURL }) else { continue }
            novos.append(SharedFile(name: nome, url: url, size: tamanho.int64Value))
        }

        sharedFilesNotice = pulados.isEmpty ? nil
            : "Não foi possível compartilhar: \(pulados.joined(separator: ", ")). "
              + "Pastas precisam ser compactadas antes."
        guard novos != sharedFiles else { return }
        sharedFiles = novos
        serverService.updateSharedFiles(novos)
    }

    /// Tira o arquivo da lista: some da página dos alunos e o link para de funcionar.
    public func removeSharedFile(id: String) {
        sharedFiles.removeAll { $0.id == id }
        fileDownloadStats.removeValue(forKey: id)
        serverService.updateSharedFiles(sharedFiles)
    }

    public func sendProfMessage(text: String) {
        chatManager.sendProfMessage(text: text)
        if let lastMsg = chatManager.messages.last, lastMsg.isProf {
            serverService.broadcastChatMessage(lastMsg)
        }
    }

    /// Fixa uma mensagem do professor no topo do chat da turma. Fixar outra substitui.
    public func pinMessage(_ message: ChatMessage) {
        guard chatManager.pin(message) else { return }
        serverService.updatePinnedMessage(message.text)
    }

    public func unpinMessage() {
        guard chatManager.unpin() else { return }
        serverService.updatePinnedMessage(nil)
    }

    /// O professor atendeu o aluno e abaixa a mão dele, como o "Abaixar a mão" do Meet.
    /// A lista muda na hora; o aviso vai só para aquele aluno, para a mão sumir da tela dele.
    public func lowerHand(clientId: String) {
        guard clientManager.clients.first(where: { $0.id == clientId })?.isHandRaised == true else { return }
        clientManager.setHandRaised(clientId: clientId, isRaised: false)
        serverService.lowerHand(clientId: clientId)
    }

    public func startStream() {
        guard !isStarting, !isStreaming, !isStopping else { return }
        isStarting = true
        Task {
            defer { self.isStarting = false }
            self.streamErrorMessage = nil

            // Sem permissão nem vale tentar: o ScreenCaptureKit falharia e o professor
            // ficaria com um "AO VIVO" que não transmite nada.
            //
            // Quem conduz daqui é o macOS. `request()` faz o sistema exibir o próprio aviso
            // ("Abrir Ajustes do Sistema" / "Negar"), levar aos Ajustes e, depois do professor
            // autorizar, oferecer "Encerrar e Reabrir" — que é o único jeito de a permissão
            // valer, porque ela não se aplica a um processo já em execução.
            //
            // O AulaCast não desenha nenhuma tela por cima disso. A versão anterior mostrava
            // um painel próprio que disparava o aviso nativo, e o professor acabava em dois
            // pedidos empilhados que reapareciam em looping. Aqui só fica um recado no painel,
            // para o caso de ele ter escolhido "Negar" ou "Mais Tarde".
            let liberada = permission.isGranted() ? true : await permission.probe()
            guard liberada else {
                self.needsScreenRecordingPermission = true

                if jaPediuPermissao {
                    // O aviso do macOS já apareceu nesta execução. Repeti-lo não muda nada:
                    // daqui em diante só reabrir o aplicativo resolve.
                    self.streamErrorMessage = "Já autorizou? Reabra o app para aplicar."
                } else {
                    jaPediuPermissao = true
                    permission.request()
                    self.streamErrorMessage = PermissaoDeTela.mensagemNegada
                }
                return
            }

            // A tentativa vingou: se a tela ainda estava pedindo autorização, não pede mais.
            liberarPermissao()

            // Antes da captura: o primeiro quadro pode chegar ao encoder antes de `startCapture`
            // voltar, e a sessão dele nasce com o fps de agora (o padrão de 30 dobraria a taxa de
            // bits alvo de uma captura a 15 fps pela transmissão inteira).
            h264EncoderService.framesPerSecond = captureService.frameRate

            await captureService.startCapture()

            // A captura pode falhar mesmo com a permissão concedida (monitor desconectado,
            // janela fechada no meio do caminho, permissão concedida sem reabrir o app).
            // Seguir daqui subia o servidor e marcava `isStreaming`, então a tela mostrava
            // "TRANSMITINDO AO VIVO" com o cronômetro correndo enquanto a turma via uma
            // imagem vazia — o pior erro possível, porque não parece erro nenhum.
            guard captureService.isRecording else {
                if captureService.errorMessage == PermissaoDeTela.mensagemNegada {
                    self.needsScreenRecordingPermission = true
                }
                self.streamErrorMessage = captureService.errorMessage
                    ?? "Não foi possível iniciar a captura da tela. Escolha a tela de novo e tente outra vez."
                return
            }

            // Sessão nova de verdade — não uma retomada depois da captura cair sozinha, que
            // mantém `isSessionOpen` true com o servidor de pé enquanto o professor clica em
            // "Iniciar Transmissão" de novo (a sala segue aberta, ADR-010). Só numa sessão nova
            // o histórico permanente de "quantos alunos passaram pela aula" deve zerar; numa
            // retomada, quem já baixou ou já entrou continua contando.
            let éSessãoNova = !isSessionOpen

            // A sala normalmente já está aberta desde a abertura do app; aqui só se reabre se
            // ela caiu (porta ocupada, falha do servidor). Subir de novo é seguro.
            abrirSala()
            guard isRoomOpen else {
                // O servidor não subiu: desfaz a captura em vez de deixá-la rodando à toa.
                await captureService.stopCapture()
                return
            }

            // Zera os tempos ANTES de fechar o arquivo da espera: o `fim` dele não pode repetir os
            // tempos por participante da transmissão anterior. Quem está conectado fica e conta daqui.
            // Uma enquete aberta na espera continua: o reset preserva quem faz parte dela (ADR-011).
            encerrarJogoDaTransmissao()
            ledger.reset(preservando: prepararEnquetesParaNovaTransmissao())
            prepararMetricasDaSessao()
            // Um arquivo de métricas por transmissão, com a captura de agora.
            serverService.reabrirSessaoDeMetricas()
            self.systemActivity.beginTransmission(
                reason: "Transmitindo a tela para os participantes na rede local"
            )
            self.isStreaming = true
            self.isSessionOpen = true
            if éSessãoNova {
                // Quem já entrou na sala de espera continua contando em "X de Y baixaram".
                clientManager.reiniciarHistoricoMantendoConectados()
            }
            self.isPaused = false
            self.pausadoPorqueAJanelaSumiu = false
            chamadaJaSalva = false
            ledger.setAccruing(true)
            self.streamState.reset()
            self.streamStartedAt = Date()
            self.updateServerURL()

            // Avisa quem já estava conectado (na sala de espera, ou depois de a captura
            // cair e a turma receber STREAM_ENDED) que a transmissão começou: sem isto o
            // WebSocket nunca cai, nada reinicia o vídeo e a página seguiria no aviso
            // anterior até recarregar.
            serverService.broadcastControlMessage(type: "STREAM_STARTED", payload: nil)
        }
    }

    /// Abre a sala de espera: servidor, Bonjour e nome mDNS. Idempotente; chamado na abertura
    /// do app e, de novo, por `startStream()` se a sala caiu. Falha vira recado, sem travar.
    public func abrirSala() {
        guard !isRoomOpen else { return }
        do {
            prepararMetricasDaSessao()
            try serverService.start()
        } catch {
            let recado = "Outro aplicativo está usando a conexão necessária (porta \(serverService.port)). Feche-o: o AulaCast tenta de novo sozinho"
            recadoDaSala = recado
            streamErrorMessage = recado
            agendarReaberturaDaSala()
            return
        }
        updateServerURL()   // a porta pode ter mudado (80 ou, ocupada, 8080)
        reaberturaDaSala?.cancel()
        reaberturaDaSala = nil
        if let recado = recadoDaSala, streamErrorMessage == recado { streamErrorMessage = nil }
        recadoDaSala = nil
        publicarEnqueteNoServidor()
        aplicarRecebimentoNoServidor()
        advertiserService.startAdvertising()
        let ipAtual = serverService.localIPAddress
        mdnsService.start(ip: ipAtual)
        ipDoNome = ipAtual
        isRoomOpen = true
        updateServerURL()
    }

    /// Espera, em segundos, antes de cada nova tentativa de `abrirSala()` depois de uma falha; a
    /// última vale para as seguintes. Os testes trocam por valores curtos.
    public var esperasParaReabrirSala: [TimeInterval] = [5, 10, 30]
    private var reaberturaDaSala: Task<Void, Never>?
    /// Recado de falha da sala, para apagá-lo quando ela reabrir (e só ele).
    private var recadoDaSala: String?

    /// Tenta `abrirSala()` de novo, com espera crescente, enquanto não há transmissão. Termina
    /// quando a sala abre, e é cancelada por `fecharSala()` (fechar de propósito). Uma transmissão
    /// em início ou em andamento segura as tentativas: quem reabre, se preciso, é o `startStream()`.
    private func agendarReaberturaDaSala() {
        guard reaberturaDaSala == nil, !isRoomOpen else { return }
        reaberturaDaSala = Task { [weak self] in
            var tentativa = 0
            while !Task.isCancelled {
                guard let esperas = self?.esperasParaReabrirSala, !esperas.isEmpty else { return }
                let espera = esperas[min(tentativa, esperas.count - 1)]
                tentativa += 1
                try? await Task.sleep(nanoseconds: UInt64(max(0, espera) * 1_000_000_000))
                guard !Task.isCancelled, let self else { return }
                if self.isRoomOpen { break }
                if self.isStarting || self.isStreaming || self.isStopping { continue }
                self.abrirSala()
                if self.isRoomOpen { break }
            }
            self?.reaberturaDaSala = nil
        }
    }

    /// Fecha a sala: derruba servidor, Bonjour e mDNS. `deProposito` cancela a reabertura
    /// automática; o servidor que cai sozinho passa `false` (a reabertura é o que se quer).
    public func fecharSala(deProposito: Bool = true) {
        if deProposito { reaberturaDaSala?.cancel(); reaberturaDaSala = nil }
        guard isRoomOpen else { return }
        if deProposito { salvarEnquetesAoFecharSala(); reiniciarJogoDaAula() }
        serverService.stop()
        advertiserService.stopAdvertising()
        mdnsService.stop()
        mdnsHostname = nil
        ipDoNome = nil
        isRoomOpen = false
    }

    /// O servidor caiu depois de subir (porta ocupada por outro app, por exemplo).
    /// Sem servidor não há sala nem transmissão: encerra tudo, mostra o motivo e tenta reabrir
    /// a sala sozinho (`agendarReaberturaDaSala`).
    private func serverDidFail(_ mensagem: String) {
        guard isRoomOpen || isSessionOpen || isStreaming else { return }
        if isSessionOpen || isStreaming { stopStream() }
        fecharSala(deProposito: false)
        recadoDaSala = mensagem
        streamErrorMessage = mensagem
        agendarReaberturaDaSala()
    }

    public func stopStream() {
        // Só a fotografia dos tempos é tirada aqui (rápido); o arquivo é gravado DEPOIS de a
        // transmissão parar, fora da thread principal: encerrar não espera o disco, e o aviso
        // de "lista salva" aparece depois que a tela já mostra tudo encerrado.
        guard !isStopping else { return }
        let fim = Date()
        let resumos = fotografiaDaChamada(em: fim)
        let teveTransmissao = isSessionOpen || isStreaming
        let enquetesParaSalvar = teveTransmissao ? encerrarEnquetesDaTransmissao() : []

        // O que a tela mostra muda NA HORA do clique: nenhuma das esperas abaixo (parar a captura
        // do sistema, o servidor, o nome na rede) segura o painel em "ao vivo".
        isStopping = true
        ledger.setAccruing(false)
        isStreaming = false
        isPaused = false
        religarJogoDaSalaDeEspera()
        pausadoPorqueAJanelaSumiu = false
        latestPreviewImage = nil

        Task {
            // Tempo de cada etapa no console (`/Applications/AulaCast.app/Contents/MacOS/AulaCast`
            // no Terminal): mostra qual espera é a lenta.
            let relogio = ContinuousClock()
            var marca = relogio.now
            func etapa(_ nome: String) {
                let ms = Int((relogio.now - marca) / .milliseconds(1))
                marca = relogio.now
                print("[Parada] \(nome): \(ms) ms")
            }

            await captureService.stopCapture()
            etapa("captura")
            // Antes de soltar o vídeo: um quadro-chave em voo entre os dois resets gravaria um
            // segmento de inicialização velho no servidor.
            self.fmp4Packager.reset()
            // A sala continua aberta: servidor, Bonjour e mDNS ficam no ar (ADR-010). Só o que
            // era da transmissão é encerrado; os participantes seguem conectados.
            // Sala fechada (o servidor caiu e `serverDidFail` já a fechou): não há a quem avisar, e
            // o aviso gravaria o estado `ended` no servidor, que a próxima sala herdaria.
            if teveTransmissao && self.isRoomOpen {
                serverService.broadcastControlMessage(type: "STREAM_ENDED", payload: ["reason": ""])
            }
            serverService.encerrarTransmissao()
            etapa("transmissão")
            // Transmissão seguinte começa do zero (o empacotador já foi zerado acima).
            self.h264EncoderService.forceNextKeyFrame()
            self.systemActivity.endTransmission()
            self.isSessionOpen = false
            self.streamState.reset()
            self.streamStartedAt = nil
            self.isStopping = false
            etapa("estado")

            await self.gravarChamada(resumos, fim: fim)
            await self.gravarEnquetes(enquetesParaSalvar, fim: fim)
        }
    }

    /// Congela a imagem para os alunos sem encerrar a transmissão: o streamer MJPEG continua
    /// reenviando o último frame recebido, então basta parar de alimentá-lo com frames novos.
    public func togglePause() {
        // O professor assumiu: a pausa passa a ser dele e não se desfaz sozinha.
        pausadoPorqueAJanelaSumiu = false
        alternarPausa(origem: "professor")
    }

    private func alternarPausa(origem: String) {
        isPaused.toggle()
        serverService.registrarEventoDeSessao(isPaused ? "pausa" : "retomada", ["origem": origem])
        streamState.setPaused(isPaused)
        ledger.setAccruing(!isPaused)
        // Ao retomar, o primeiro quadro tem de ser um quadro-chave: a referência dos alunos é a
        // de antes da pausa, e a tela pode ser outra.
        if !isPaused { h264EncoderService.forceNextKeyFrame() }
        serverService.broadcastControlMessage(type: isPaused ? "STREAM_PAUSED" : "STREAM_RESUMED", payload: nil)
        // Voltou da pausa: o jogo que o anfitrião ligou na pausa acaba (todos voltam a assistir).
        if !isPaused, jogo.habilitado { encerrarJogoDaTransmissao() }
    }

    /// Relê o IP da máquina e, se a sala estiver aberta, refaz o nome `.local` quando ele mudou.
    public func updateServerURL() {
        let ip = serverService.localIPAddress
        if isRoomOpen, let registrado = ipDoNome, registrado != ip {
            serverService.registrarEventoDeSessao("rede", ["de": registrado, "para": ip])
        }
        self.serverURLString = "http://\(ip)\(sufixoDaPorta)"

        // Trocou de rede no meio da aula: o nome `.local` seguia apontando para o IP antigo, e o
        // painel, que prefere o nome, passava a mostrar um endereço que não leva a lugar nenhum.
        // Retira o nome e o registra de novo no IP novo; até confirmar, o painel mostra o IP.
        if isRoomOpen, let registrado = ipDoNome, registrado != ip {
            mdnsHostname = nil
            mdnsService.stop()
            mdnsService.start(ip: ip)
            ipDoNome = ip
        }
    }
}

// MARK: - FrameReceiverProtocol
extension MainViewModel: FrameReceiverProtocol {
    /// Encaminha direto para o encoder, sem passar pela MainActor: saltar de thread a cada quadro
    /// adiciona latência e ainda segura os buffers do pool da captura.
    public nonisolated func didReceiveSampleBuffer(_ sampleBuffer: CMSampleBuffer) {
        // Em pausa nenhum codificador recebe quadro. O H.264 não pode "assistir" à pausa: ele
        // usa cada quadro como referência do seguinte, e quem a descarta só na saída entrega,
        // ao retomar, diferenças calculadas sobre imagens que o aluno nunca recebeu — um
        // fantasma do que o professor mostrou durante a pausa, visível até o próximo quadro-chave.
        guard !streamState.isPaused else { return }
        // O H.264 vai primeiro: o JPEG, feito na mesma thread, não deve somar-se ao atraso dele.
        h264EncoderService.encode(sampleBuffer: sampleBuffer)
        encoderService.encode(sampleBuffer: sampleBuffer)
    }
}

// MARK: - EncodedFrameReceiverProtocol
extension MainViewModel: EncodedFrameReceiverProtocol {
    public nonisolated func didReceiveEncodedFrame(data: Data, isKeyFrame: Bool) {
        guard !streamState.isPaused else { return }

        // broadcastFrame é thread-safe; só a atualização da prévia precisa da main thread.
        serverService.broadcastFrame(data)

        guard streamState.shouldUpdatePreview() else { return }
        Task { @MainActor in
            self.latestPreviewImage = NSImage(data: data)
        }
    }
}

// MARK: - FMP4FragmentReceiverProtocol
extension MainViewModel: FMP4FragmentReceiverProtocol {
    public nonisolated func didReceiveFragment(_ data: Data, isInitSegment: Bool, isKeyFrame: Bool) {
        // Mesmo portão do MJPEG: com a aula pausada, ninguém recebe atualização nova em
        // nenhuma das duas rotas — é o que sustenta o "modo pausado" sem tratamento especial.
        // O segmento de inicialização passa mesmo em pausa: descartá-lo deixaria o servidor com
        // um `avcC` velho enquanto o empacotador acha que já o enviou.
        guard isInitSegment || !streamState.isPaused else { return }
        serverService.broadcastVideoFragment(data, isInitSegment: isInitSegment, isKeyFrame: isKeyFrame)
    }
}

/// Estado compartilhado entre a MainActor e a thread de captura, protegido por lock.
public final class StreamRuntimeState: @unchecked Sendable {
    private let lock = NSLock()
    private var paused = false
    private var lastPreviewUpdate: Date = .distantPast

    public var isPaused: Bool {
        lock.lock()
        defer { lock.unlock() }
        return paused
    }

    public func setPaused(_ value: Bool) {
        lock.lock()
        paused = value
        lock.unlock()
    }

    /// Limita a prévia local a ~2 fps — ela é só um retorno visual para o professor
    /// e não deve competir com a transmissão pelos recursos da máquina.
    public func shouldUpdatePreview() -> Bool {
        lock.lock()
        defer { lock.unlock() }
        let now = Date()
        guard now.timeIntervalSince(lastPreviewUpdate) > 0.5 else { return false }
        lastPreviewUpdate = now
        return true
    }

    public func reset() {
        lock.lock()
        paused = false
        lastPreviewUpdate = .distantPast
        lock.unlock()
    }
}

// MARK: - Arquivo de métricas da sessão (só depuração)
extension MainViewModel {
    /// Antes de subir o servidor: o que o `inicio` traz da captura (sem títulos de janela) e de onde
    /// o `fim` tira os tempos por aluno.
    fileprivate func prepararMetricasDaSessao() {
        let res = captureService.resolution, fps = captureService.frameRate
        let alvo = H264FrameEncoder.taxaMediaBps(largura: Int(res.width), altura: Int(res.height), fps: fps)
        configAnterior = configuracaoAtual()
        caixaDeConfiguracao.definir(configDeCaptura())
        serverService.configurarSessaoDeMetricas(contexto: [
            "resolucao": res.rawValue, "fps": fps, "taxaAlvoMbps": Double(alvo) / 1_000_000,
            "fonte": configAnterior.fonte, "appsOcultos": configAnterior.ocultos
        ], tempos: { [ledger] in ledger.temposPorNome() }, configuracao: { [caixa = caixaDeConfiguracao, encoder = h264EncoderService] in
            var c = caixa.ler()
            if let a = encoder.aplicado { c.taxaAlvoBps = a.taxaBps; c.fpsEncoder = a.fps }
            return c
        })
    }

    /// Genérico para abrir o `any ScreenCaptureProtocol` e alcançar o `objectWillChange` dele.
    fileprivate func observarConfiguracaoDaCaptura<C: ScreenCaptureProtocol>(_ captura: C) {
        captura.objectWillChange
            .receive(on: RunLoop.main)
            .sink { [weak self] _ in self?.registrarMudancaDeConfiguracao() }
            .store(in: &cancellables)
    }

    fileprivate func configuracaoAtual() -> ConfiguracaoDeMetricas {
        let tipo = captureService.selectedSource?.type
        return ConfiguracaoDeMetricas(resolucao: captureService.resolution.rawValue, fps: captureService.frameRate,
                                      fonte: tipo == .window ? "janela" : "monitor", ocultos: captureService.appsOcultos.count)
    }

    fileprivate func configDeCaptura() -> ConfigDeCaptura {
        let res = captureService.resolution, fps = captureService.frameRate
        return ConfigDeCaptura(resolucao: res.rawValue, fpsAlvo: fps,
                               taxaAlvoBps: H264FrameEncoder.taxaMediaBps(largura: Int(res.width), altura: Int(res.height), fps: fps),
                               fonte: captureService.selectedSource?.type == .window ? "janela" : "monitor")
    }

    fileprivate func registrarMudancaDeConfiguracao() {
        caixaDeConfiguracao.definir(configDeCaptura())
        // Também na sala de espera (a próxima sessão do encoder já nasce com o fps escolhido) e
        // ao vivo (o encoder atualiza a sessão no lugar, sem cortar o vídeo).
        h264EncoderService.framesPerSecond = captureService.frameRate
        let agora = configuracaoAtual()
        defer { configAnterior = agora }
        guard isSessionOpen, agora != configAnterior else { return }
        if agora.resolucao != configAnterior.resolucao || agora.fps != configAnterior.fps || agora.fonte != configAnterior.fonte {
            // Um único evento por mudança (o bloco de configuração sobe uma vez), só com os campos que mudaram.
            var dados: [String: Any] = [:]
            if agora.resolucao != configAnterior.resolucao { dados["resolucaoDe"] = configAnterior.resolucao; dados["resolucaoPara"] = agora.resolucao }
            if agora.fps != configAnterior.fps { dados["fpsDe"] = configAnterior.fps; dados["fpsPara"] = agora.fps }
            if agora.fonte != configAnterior.fonte { dados["fonteDe"] = configAnterior.fonte; dados["fontePara"] = agora.fonte }
            // O que o encoder usa de verdade: ele só lê fps e taxa ao criar a sessão.
            let aplicado = h264EncoderService.aplicado
            let escolhida = configDeCaptura()
            dados["taxaAlvoBpsAplicada"] = aplicado?.taxaBps ?? NSNull()
            dados["encoderAtualizado"] = aplicado != nil && aplicado?.fps == escolhida.fpsAlvo && aplicado?.taxaBps == escolhida.taxaAlvoBps
            serverService.registrarEventoDeSessao("config", dados)
        }
        if agora.ocultos != configAnterior.ocultos {
            serverService.registrarEventoDeSessao("apps", ["ocultos": agora.ocultos])
        }
    }

    fileprivate func registrarEventoDoChat() {
        serverService.registrarEventoDeSessao("chat", ["ligado": isChatEnabled, "alunosVeemUnsAosOutros": isStudentChatVisibleToClass])
    }

    /// `confirmado` com nome novo, `perdido` com `nil`; um nome diferente do anterior sem ter sido
    /// perdido é o sistema renomeando por conflito (`aulacast-2.local`).
    fileprivate func registrarEventoDoMDNS(_ nome: String?) {
        let estado: String
        if nome == nil { estado = "perdido" } else if let anterior = mdnsHostname, anterior != nome { estado = "conflito" } else { estado = "confirmado" }
        serverService.registrarEventoDeSessao("mdns", ["estado": estado, "nome": nome ?? ""])
    }
}

struct ConfiguracaoDeMetricas: Equatable {
    var resolucao = "", fps = 0, fonte = "monitor", ocultos = 0
}

// MARK: - CaptureLifecycleObserverProtocol
extension MainViewModel: CaptureLifecycleObserverProtocol {
    /// A captura caiu sozinha: encerra a sessão de forma limpa, avisa o professor na
    /// interface e conta aos alunos, em vez de deixar todo mundo com a imagem congelada.
    public func captureDidStopUnexpectedly(reason: String) {
        guard isStreaming else { return }

        // Só a categoria: o texto pode citar o título de uma janela, que não vai para o arquivo.
        serverService.registrarEventoDeSessao("captura", ["motivo": reason.hasPrefix("A janela") ? "janela fechada" : "erro do sistema"])
        streamErrorMessage = reason

        // O servidor continua no ar de propósito: assim os alunos recebem o aviso,
        // seguem no chat e voltam a ver a aula quando o professor reiniciar — em vez
        // de caírem para a tela de "Reconectando" sem saber o que aconteceu.
        serverService.broadcastControlMessage(type: "STREAM_ENDED", payload: ["reason": reason])

        // A proteção contra o sono continua segurada de propósito, e é o mesmo motivo pelo
        // qual o servidor segue no ar: a turma continua conectada.
        //
        // Soltá-la aqui desfazia justamente o que as linhas acima tentam fazer. Nesta
        // máquina o macOS está configurado para dormir em 1 minuto ocioso — então, um
        // minuto depois da queda, o Mac dormia, todas as conexões caíam e os alunos iam
        // para "Reconectando" enquanto o professor ainda estava lendo o aviso do erro.
        // Quem encerra a sessão de verdade é "Parar Transmissão", e é lá que ela é liberada.
        // A tela passa a mostrar "parou" primeiro; o arquivo é gravado depois, sem travar a interface.
        let fim = Date()
        let resumos = fotografiaDaChamada(em: fim)
        ledger.setAccruing(false)
        isStreaming = false
        isPaused = false
        religarJogoDaSalaDeEspera()
        pausadoPorqueAJanelaSumiu = false
        streamState.reset()
        streamStartedAt = nil
        latestPreviewImage = nil
        let enquetesParaSalvar = encerrarEnquetesDaTransmissao()
        Task {
            await gravarChamada(resumos, fim: fim)
            await gravarEnquetes(enquetesParaSalvar, fim: fim)
        }
    }

    public func captureDidReportError(_ message: String) {
        streamErrorMessage = message
    }

    /// Pausa em vez de mostrar a última imagem congelada como se fosse ao vivo. Não troca
    /// para o monitor inteiro por conta própria: o professor escolheu uma janela justamente
    /// para não mostrar o resto da tela.
    public func captureSourceDidDisappear(sourceName: String) {
        guard isStreaming else { return }
        streamErrorMessage = "A janela “\(sourceName)” foi fechada ou minimizada, e a transmissão "
            + "foi pausada. Reabra a janela ou escolha outra fonte para continuar."
        if !isPaused {
            alternarPausa(origem: "janela")
            pausadoPorqueAJanelaSumiu = true
        }
    }

    public func captureSourceIsAvailableAgain() {
        guard pausadoPorqueAJanelaSumiu else { return }
        pausadoPorqueAJanelaSumiu = false
        if isPaused { alternarPausa(origem: "janela") }
        streamErrorMessage = nil
    }
}

// MARK: - ChatObserverProtocol
extension MainViewModel: ChatObserverProtocol {
    public nonisolated func didReceiveChatMessage(_ message: ChatMessage) {
        Task { @MainActor in
            self.chatManager.addMessage(message)
            if !message.isProf { self.studentMessagesReceived += 1 }
        }
    }
}

// MARK: - HandRaiseObserverProtocol
extension MainViewModel: HandRaiseObserverProtocol {
    public nonisolated func didToggleHandRaise(clientId: String, displayName: String, isRaised: Bool) {
        Task { @MainActor in
            // O nome já chegou pelo IDENTIFY (é dele que o servidor tira o `displayName`);
            // aqui só muda a mão.
            self.clientManager.setHandRaised(clientId: clientId, isRaised: isRaised)
        }
    }
}

// MARK: - StudentPresenceObserverProtocol
extension MainViewModel: StudentPresenceObserverProtocol {
    public nonisolated func didIdentifyStudent(clientId: String, name: String) {
        Task { @MainActor in
            self.clientManager.identify(clientId: clientId, name: name)
            self.ledger.identified(clientId: clientId, name: name)
            self.enquetes.consolidarVotos()
            // Reconexão: o voto de volta vem do navegador (POLL_VOTE); o servidor só reenvia o resultado de enquete encerrada.
            self.enviarEstadoDaEnquete(a: clientId)
            self.enviarEstadoDoJogo(aoIdentificar: clientId)
        }
    }

    public nonisolated func didChangeWatching(clientId: String, isWatching: Bool) {
        Task { @MainActor in
            self.clientManager.setWatching(clientId: clientId, isWatching: isWatching)
            self.ledger.visibility(clientId: clientId, visible: isWatching)
        }
    }

    public nonisolated func didReceiveEnvironment(clientId: String, userAgent: String) {
        Task { @MainActor in self.ledger.environment(clientId: clientId, userAgent: userAgent) }
    }
}

// MARK: - ClientObserverProtocol
extension MainViewModel: ClientObserverProtocol {
    public nonisolated func didClientConnect(_ client: ConnectedClient) {
        Task { @MainActor in
            // Preserva o id vindo do handshake: é a chave usada para identificar o aluno e
            // levantar a mão depois.
            self.clientManager.addOrUpdateClient(client)
            self.ledger.connected(clientId: client.id, ip: client.ipAddress, visible: client.isWatching)
        }
    }

    public nonisolated func didClientDisconnect(clientId: String) {
        Task { @MainActor in
            let pessoa = self.ledger.pessoaId(clientId: clientId)
            self.clientManager.removeClient(id: clientId)
            self.ledger.disconnected(clientId: clientId)
            self.jogoConexaoCaiu(pessoaId: pessoa)
        }
    }
}
// MARK: - PollObserverProtocol
extension MainViewModel: PollObserverProtocol {
    public nonisolated func didReceivePollVote(clientId: String, pollId: String, options: [String]) {
        Task { @MainActor in self.receberVoto(clientId: clientId, pollId: pollId, options: options) }
    }
}
