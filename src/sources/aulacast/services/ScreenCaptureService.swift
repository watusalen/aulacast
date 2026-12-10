import Foundation
import ScreenCaptureKit
import CoreMedia
import Combine
import AppKit

/// Serviço responsável estritamente pelo controle do streaming da ScreenCaptureKit (SRP, LSP).
public final class ScreenCaptureService: NSObject, ScreenCaptureProtocol {
    @Published public var availableSources: [DisplaySource] = []
    @Published public var isRecording: Bool = false {
        didSet {
            guard oldValue != isRecording else { return }
            atualizarObservadorDeLancamentos()
        }
    }
    @Published public var errorMessage: String?

    /// Trocar a fonte no meio da aula deve valer na hora, sem parar e reiniciar a transmissão.
    @Published public var selectedSource: DisplaySource? {
        didSet {
            guard isRecording, oldValue?.id != selectedSource?.id else { return }
            // Uma troca por vez, e só a última vale. Cada troca montava o filtro por conta
            // própria: o de monitor espera o sistema (centenas de ms), o de janela sai na
            // hora. Clicar em Monitor e logo em uma Janela aplicava a janela primeiro e o
            // monitor depois — a tela mostrava a janela escolhida e a turma via o monitor
            // inteiro, justamente o contrário do que o professor quis esconder.
            trocaDeFonte?.cancel()
            trocaDeFonte = Task { @MainActor in await self.applyContentFilterChange() }
        }
    }
    private var trocaDeFonte: Task<Void, Never>?

    /// Confere, enquanto uma janela é transmitida, se ela ainda existe.
    ///
    /// Fechar só a janela (com o aplicativo dela aberto) ou minimizá-la não gera erro no
    /// ScreenCaptureKit: os quadros apenas param. O painel seguia "AO VIVO" e a turma ficava
    /// olhando a última imagem congelada, sem ninguém saber o que tinha acontecido.
    private var vigiaDaJanela: Task<Void, Never>?

    /// Idem para a qualidade: mudar durante a transmissão precisa surtir efeito imediato.
    @Published public var resolution: VideoResolution = .p720 {
        didSet {
            guard isRecording, oldValue != resolution else { return }
            Task { await applyConfigurationChange() }
        }
    }

    @Published public var frameRate: Int = 15 {
        didSet {
            guard isRecording, oldValue != frameRate else { return }
            Task { await applyConfigurationChange() }
        }
    }

    /// Apps que o professor marcou para nunca aparecer quando o monitor inteiro é a fonte.
    ///
    /// Só vale para a captura de monitor: uma janela específica como fonte já mostra só ela,
    /// então não há nada para esconder dentro dela. Some da transmissão mesmo em tela cheia,
    /// igual ao que já acontece com a própria janela do AulaCast — ver `filtroDeMonitor`.
    /// Por padrão o AulaCast fica OCULTO da transmissão (o painel mostra a conversa reservada de
    /// cada participante e a lista da turma). Com isto ligado ele se comporta como um app normal:
    /// aparece na captura do monitor e pode ser escolhido como janela. Persistido entre execuções.
    @Published public var mostrarOAulaCast: Bool {
        didSet {
            guard oldValue != mostrarOAulaCast else { return }
            preferencias.set(mostrarOAulaCast, forKey: Self.chaveMostrarOAulaCast)
            Task { await fetchAvailableSources() }
            guard isRecording, selectedSource?.type == .display else { return }
            trocaDeFonte?.cancel()
            trocaDeFonte = Task { @MainActor in await self.applyContentFilterChange() }
        }
    }

    public static let chaveMostrarOAulaCast = "aulacast.mostrarOAulaCast.v1"
    private let preferencias: UserDefaults

    /// Decisão pura de quem sai da captura do monitor: o próprio AulaCast (a menos que o
    /// usuário o libere) e os apps marcados como ocultos.
    public static func deveExcluirDaCaptura(
        processID: Int32, bundleID: String?, processoAtual: Int32,
        mostrarOAulaCast: Bool, escondidos: Set<String>
    ) -> Bool {
        if processID == processoAtual { return !mostrarOAulaCast }
        guard let bundleID, !bundleID.isEmpty else { return false }
        return escondidos.contains(bundleID)
    }

    @Published public var hiddenBundleIDs: Set<String> {
        didSet {
            guard oldValue != hiddenBundleIDs else { return }
            salvarAppsOcultos()
            guard isRecording, selectedSource?.type == .display else { return }
            trocaDeFonte?.cancel()
            trocaDeFonte = Task { @MainActor in await self.applyContentFilterChange() }
        }
    }

    /// bundle ID -> nome, para listar um app oculto mesmo quando ele não está em execução.
    private var nomesDosApps: [String: String]
    private let store: HiddenAppsStore

    public var appsOcultos: [HiddenApp] {
        HiddenAppsStore.ordenados(hiddenBundleIDs.map {
            HiddenApp(bundleID: $0, nome: nomesDosApps[$0] ?? $0)
        })
    }

    public func ocultarApp(bundleID: String, nome: String) {
        nomesDosApps[bundleID] = nome
        hiddenBundleIDs.insert(bundleID)
    }

    public func mostrarApp(bundleID: String) {
        hiddenBundleIDs.remove(bundleID)
        nomesDosApps[bundleID] = nil
    }

    public func esquecerTodosOsAppsOcultos() {
        hiddenBundleIDs = []
        nomesDosApps = [:]
    }

    private func salvarAppsOcultos() {
        store.salvar(appsOcultos)
    }

    // MARK: - App oculto que abre depois do filtro

    private var observadorDeLancamentos: NSObjectProtocol?
    private var refazerFiltro: [Task<Void, Never>] = []

    /// Decisão pura: um app que acabou de abrir exige refazer o filtro?
    public static func deveRefazerFiltro(bundleID: String?, escondidos: Set<String>, gravandoMonitor: Bool) -> Bool {
        guard gravandoMonitor, let bundleID, !bundleID.isEmpty else { return false }
        return escondidos.contains(bundleID)
    }

    /// `filtroDeMonitor` exclui os apps ocultos que estão rodando NO MOMENTO em que o filtro
    /// é criado. Um app oculto que abre depois não está nessa lista. Enquanto há transmissão,
    /// ouvimos os lançamentos e refazemos o filtro (150 ms e de novo 600 ms, porque a lista do
    /// ScreenCaptureKit pode demorar a enxergar o app novo).
    /// Limite honesto: o app pode aparecer para a turma por uma fração de segundo, até o
    /// filtro ser refeito.
    private func atualizarObservadorDeLancamentos() {
        if let token = observadorDeLancamentos {
            NSWorkspace.shared.notificationCenter.removeObserver(token)
            observadorDeLancamentos = nil
        }
        refazerFiltro.forEach { $0.cancel() }
        refazerFiltro = []
        guard isRecording else { return }

        observadorDeLancamentos = NSWorkspace.shared.notificationCenter.addObserver(
            forName: NSWorkspace.didLaunchApplicationNotification, object: nil, queue: .main
        ) { [weak self] notificacao in
            let app = notificacao.userInfo?[NSWorkspace.applicationUserInfoKey] as? NSRunningApplication
            let bundleID = app?.bundleIdentifier
            MainActor.assumeIsolated { self?.appAbriu(bundleID: bundleID) }
        }
    }

    @MainActor
    private func appAbriu(bundleID: String?) {
        guard Self.deveRefazerFiltro(
            bundleID: bundleID,
            escondidos: hiddenBundleIDs,
            gravandoMonitor: isRecording && selectedSource?.type == .display
        ) else { return }
        for atrasoMs: UInt64 in [150, 600] {
            refazerFiltro.append(Task { @MainActor [weak self] in
                try? await Task.sleep(nanoseconds: atrasoMs * 1_000_000)
                guard !Task.isCancelled, let self, self.isRecording,
                      self.selectedSource?.type == .display else { return }
                await self.applyContentFilterChange()
            })
        }
    }

    public weak var frameReceiver: FrameReceiverProtocol?
    public weak var lifecycleObserver: CaptureLifecycleObserverProtocol?
    
    private let contentFetcher: ShareableContentFetcher
    private var stream: SCStream?
    private let captureQueue = DispatchQueue(label: "br.com.ifpi.aulacast.captureQueue", qos: .userInteractive)
    
    public init(contentFetcher: ShareableContentFetcher = ShareableContentFetcher(),
                store: HiddenAppsStore = HiddenAppsStore(),
                preferencias: UserDefaults = .standard) {
        self.contentFetcher = contentFetcher
        self.store = store
        self.preferencias = preferencias
        // Sem pergunta: o AulaCast SAI da captura da tela inteira (o painel mostra conversas e a lista),
        // mas a janela dele continua na lista de fontes, para transmitir sozinha como a de qualquer app.
        self.mostrarOAulaCast = false
        let salvos = store.carregar()
        self.hiddenBundleIDs = Set(salvos.map(\.bundleID))
        self.nomesDosApps = Dictionary(salvos.map { ($0.bundleID, $0.nome) }, uniquingKeysWith: { $1 })
        super.init()
    }
    
    public func fetchAvailableSources() async {
        do {
            let sources = try await contentFetcher.fetchSources(incluirOAulaCast: true)
            await MainActor.run {
                self.availableSources = sources

                guard !self.isRecording else {
                    // Durante a transmissão a escolha não é mexida: se a janela transmitida
                    // for fechada, quem avisa é o próprio SCStream, com o motivo do erro.
                    return
                }

                // A janela escolhida pode ter sido fechada desde a última busca. Sem isto,
                // "Iniciar Transmissão" apontaria para uma janela que não existe mais.
                let escolhaSumiu = self.selectedSource.map { atual in
                    !sources.contains(where: { $0.id == atual.id })
                } ?? true

                if escolhaSumiu {
                    self.selectedSource = sources.first
                }
            }
        } catch {
            await MainActor.run {
                self.errorMessage = "Não foi possível listar as telas e janelas. Verifique a permissão de Gravação de Tela e toque em Atualizar."
            }
        }
    }
    
    public func startCapture() async {
        // Uma segunda chamada com a captura já de pé criava outro SCStream e perdia a
        // referência ao primeiro, que seguia capturando a tela até o app fechar.
        guard stream == nil else { return }

        guard let source = selectedSource else {
            await MainActor.run {
                self.errorMessage = "Escolha uma tela ou janela para transmitir"
            }
            return
        }
        
        do {
            guard let filter = await makeContentFilter(for: source) else { return }
            let config = makeConfiguration(for: source)

            let stream = SCStream(filter: filter, configuration: config, delegate: self)
            try stream.addStreamOutput(self, type: .screen, sampleHandlerQueue: captureQueue)
            
            try await stream.startCapture()
            await MainActor.run {
                self.stream = stream
                self.isRecording = true
                self.vigiarJanelaTransmitida()
            }
        } catch {
            await MainActor.run {
                self.errorMessage = PermissaoDeTela.ehNegada(error)
                    ? PermissaoDeTela.mensagemNegada
                    : "Não foi possível começar a capturar a tela. Escolha a tela de novo e inicie a transmissão."
            }
        }
    }
    
    private func makeContentFilter(for source: DisplaySource) async -> SCContentFilter? {
        if let scDisplay = source.scDisplay {
            return await filtroDeMonitor(scDisplay)
        }
        if let scWindow = source.scWindow {
            return SCContentFilter(desktopIndependentWindow: scWindow)
        }
        return nil
    }

    /// Monitor inteiro, com a janela do próprio AulaCast e os apps marcados como ocultos
    /// fora do quadro.
    ///
    /// Isto não é cosmético: o painel do professor mostra a conversa reservada com cada
    /// aluno e a lista da turma. Se ele entrar na transmissão, a sala inteira vê — além do
    /// espelho infinito da prévia exibindo a si mesma. Os apps de `hiddenBundleIDs` seguem
    /// a mesma lógica por escolha do professor (Mensagens, um gerenciador de senhas etc.):
    /// somem mesmo em tela cheia, porque a exclusão é por aplicativo, não por janela.
    ///
    /// Antes a exclusão falhava **em silêncio**: a consulta ao sistema era feita com `try?`
    /// e, quando não respondia, devolvia lista vazia — nada era excluído e a transmissão
    /// saía com o painel dentro, sem nenhum aviso. Aqui a consulta é tentada de novo e, se
    /// ainda assim falhar, a captura não começa: é melhor o professor ver um erro do que a
    /// turma ver o que não devia.
    private func filtroDeMonitor(_ display: SCDisplay) async -> SCContentFilter? {
        let processoAtual = ProcessInfo.processInfo.processIdentifier
        let escondidos = hiddenBundleIDs

        guard let conteudo = await conteudoCompartilhavel() else {
            await relatarErro(
                "Não foi possível preparar a captura sem expor a janela do AulaCast. "
                + "Tente iniciar a transmissão de novo."
            )
            return nil
        }

        let mostrarOApp = mostrarOAulaCast
        func excluir(processID: Int32, bundleID: String?) -> Bool {
            Self.deveExcluirDaCaptura(processID: processID, bundleID: bundleID, processoAtual: processoAtual,
                                      mostrarOAulaCast: mostrarOApp, escondidos: escondidos)
        }

        let aplicativosAExcluir = conteudo.applications.filter {
            excluir(processID: $0.processID, bundleID: $0.bundleIdentifier)
        }
        if !aplicativosAExcluir.isEmpty {
            return SCContentFilter(
                display: display,
                excludingApplications: aplicativosAExcluir,
                exceptingWindows: []
            )
        }

        // Nenhum dos dois consta na lista de aplicativos compartilháveis (acontece com o
        // AulaCast minimizado, ou um app oculto que não está rodando). Excluir pelas janelas
        // chega ao mesmo resultado sem depender daquela lista — e uma lista vazia aqui é
        // legítima: sem janela na tela, não há o que esconder.
        let janelasAExcluir = conteudo.windows.filter {
            guard let dono = $0.owningApplication else { return false }
            return excluir(processID: dono.processID, bundleID: dono.bundleIdentifier)
        }
        return SCContentFilter(display: display, excludingWindows: janelasAExcluir)
    }

    /// Duas tentativas: logo depois de abrir o app a primeira consulta às vezes falha.
    private func conteudoCompartilhavel() async -> SCShareableContent? {
        for tentativa in 0..<2 {
            do {
                return try await SCShareableContent.excludingDesktopWindows(
                    false,
                    onScreenWindowsOnly: false
                )
            } catch {
                if PermissaoDeTela.ehNegada(error) {
                    await MainActor.run { self.errorMessage = PermissaoDeTela.mensagemNegada }
                    return nil
                }
            }
            if tentativa == 0 {
                try? await Task.sleep(nanoseconds: 200_000_000)
            }
        }
        return nil
    }

    private func makeConfiguration(for source: DisplaySource?) -> SCStreamConfiguration {
        let config = SCStreamConfiguration()
        // Saída na proporção da própria fonte, como no exemplo de captura da Apple, e não
        // num 16:9 fixo. Medido nesta máquina: o monitor 16:10 saía com faixas pretas nas
        // laterais, e uma janela ficava encostada no canto esquerdo com uma faixa preta do
        // outro lado — espaço desperdiçado na tela do aluno e imagem fora do centro.
        let (largura, altura) = source.map(Self.tamanhoEmPixels(de:)).map {
            Self.tamanhoDeSaida(
                pixels: $0,
                limite: CGSize(width: CGFloat(resolution.width), height: CGFloat(resolution.height))
            )
        } ?? (Int(resolution.width), Int(resolution.height))
        config.width = largura
        config.height = altura
        config.minimumFrameInterval = CMTime(value: 1, timescale: CMTimeScale(frameRate))
        config.queueDepth = 5
        config.pixelFormat = kCVPixelFormatType_32BGRA
        return config
    }

    /// Maior tamanho que cabe no limite da qualidade escolhida, mantendo a proporção da
    /// fonte e sem nunca ampliar além dos pixels que ela tem (ampliar só gasta rede).
    /// Dimensões pares, que é o que os codificadores de vídeo esperam.
    public static func tamanhoDeSaida(pixels: CGSize, limite: CGSize) -> (largura: Int, altura: Int) {
        guard pixels.width >= 2, pixels.height >= 2 else {
            return (Int(limite.width), Int(limite.height))
        }
        let fator = min(1, limite.width / pixels.width, limite.height / pixels.height)
        func par(_ v: CGFloat) -> Int { max(2, Int(v.rounded(.down)) / 2 * 2) }
        return (par(pixels.width * fator), par(pixels.height * fator))
    }

    /// Tamanho real da fonte em pixels (pontos × escala Retina da tela onde ela está).
    private static func tamanhoEmPixels(de source: DisplaySource) -> CGSize {
        if let monitor = source.scDisplay {
            let escala = escalaDaTela(monitor.displayID)
            return CGSize(width: CGFloat(monitor.width) * escala, height: CGFloat(monitor.height) * escala)
        }
        if let janela = source.scWindow {
            let centro = CGPoint(x: janela.frame.midX, y: janela.frame.midY)
            let escala = escalaDaTela(telaQueContem(centro) ?? CGMainDisplayID())
            return CGSize(width: janela.frame.width * escala, height: janela.frame.height * escala)
        }
        return .zero
    }

    /// Pixels por ponto da tela, pelo CoreGraphics (pode ser lido fora da thread principal).
    private static func escalaDaTela(_ id: CGDirectDisplayID) -> CGFloat {
        guard let modo = CGDisplayCopyDisplayMode(id), modo.width > 0 else { return 2 }
        return max(1, CGFloat(modo.pixelWidth) / CGFloat(modo.width))
    }

    private static func telaQueContem(_ ponto: CGPoint) -> CGDirectDisplayID? {
        var ids = [CGDirectDisplayID](repeating: 0, count: 16)
        var quantas: UInt32 = 0
        guard CGGetActiveDisplayList(16, &ids, &quantas) == .success else { return nil }
        return ids.prefix(Int(quantas)).first { CGDisplayBounds($0).contains(ponto) }
    }

    /// Troca a tela/janela transmitida sem derrubar a sessão: os alunos continuam conectados.
    @MainActor
    private func applyContentFilterChange() async {
        guard let stream = self.stream,
              let source = selectedSource,
              let filter = await makeContentFilter(for: source) else { return }
        // Enquanto o filtro era montado o professor pode ter escolhido outra fonte: essa
        // troca mais nova é que vale, e esta não pode passar por cima dela.
        guard !Task.isCancelled, selectedSource?.id == source.id, self.stream === stream else { return }
        do {
            // Tamanho primeiro, conteúdo depois (a ordem do exemplo da Apple): a fonte nova
            // pode ter outra proporção.
            try await stream.updateConfiguration(makeConfiguration(for: source))
            try await stream.updateContentFilter(filter)
            vigiarJanelaTransmitida()
            lifecycleObserver?.captureSourceIsAvailableAgain()
        } catch {
            await relatarErro("Não foi possível trocar a tela ou janela. Escolha outra e tente de novo.")
        }
    }

    /// (Re)começa a vigiar a fonte atual. Monitor não some, então só janela é vigiada.
    @MainActor
    private func vigiarJanelaTransmitida() {
        vigiaDaJanela?.cancel()
        vigiaDaJanela = nil
        guard let fonte = selectedSource, let janela = fonte.scWindow else { return }
        let idDaJanela = janela.windowID
        let nome = SourceNaming.title(fonte)

        vigiaDaJanela = Task { @MainActor [weak self] in
            var sumiu = false
            while !Task.isCancelled {
                try? await Task.sleep(nanoseconds: 700_000_000)
                guard let self, self.isRecording, self.selectedSource?.id == fonte.id else { return }
                let existe = Self.janelaExiste(idDaJanela)
                if !existe && !sumiu {
                    sumiu = true
                    self.lifecycleObserver?.captureSourceDidDisappear(sourceName: nome)
                } else if existe && sumiu {
                    sumiu = false
                    self.lifecycleObserver?.captureSourceIsAvailableAgain()
                }
            }
        }
    }

    /// A janela ainda está no servidor de janelas? Fechada ou minimizada, ela sai da lista.
    public static func janelaExiste(_ id: CGWindowID) -> Bool {
        let lista = CGWindowListCopyWindowInfo([.optionIncludingWindow], id) as? [[String: Any]]
        return !(lista ?? []).isEmpty
    }

    /// Guarda o erro e, com a transmissão no ar, avisa o painel. Antes o erro ficava só
    /// em `errorMessage`, que nenhuma tela lê: o professor via a fonte nova selecionada e
    /// a turma seguia recebendo a antiga, sem aviso nenhum.
    private func relatarErro(_ mensagem: String) async {
        await MainActor.run {
            self.errorMessage = mensagem
            if self.isRecording {
                self.lifecycleObserver?.captureDidReportError(mensagem)
            }
        }
    }

    /// Aplica resolução/taxa de quadros novas na transmissão em andamento.
    private func applyConfigurationChange() async {
        guard let stream = self.stream else { return }
        do {
            try await stream.updateConfiguration(makeConfiguration(for: selectedSource))
        } catch {
            await relatarErro("Não foi possível aplicar a qualidade. Tente de novo.")
        }
    }

    public func stopCapture() async {
        guard let stream = self.stream else { return }
        do {
            try await stream.stopCapture()
        } catch {
            await MainActor.run {
                self.errorMessage = "Não foi possível encerrar a captura da tela. Feche o AulaCast e abra de novo se a tela continuar sendo capturada."
            }
        }
        await MainActor.run {
            self.vigiaDaJanela?.cancel()
            self.vigiaDaJanela = nil
        }
        // Mesmo com erro o stream é abandonado: o painel já vai mostrar a transmissão
        // parada, e guardar a referência fazia o próximo "Iniciar" ser recusado (ou, antes,
        // criar um segundo stream por cima do primeiro).
        await MainActor.run {
            if self.stream === stream {
                self.stream = nil
                self.isRecording = false
            }
        }
    }
}

// MARK: - SCStreamOutput & SCStreamDelegate
extension ScreenCaptureService: SCStreamOutput, SCStreamDelegate {
    public nonisolated func stream(_ stream: SCStream, didOutputSampleBuffer sampleBuffer: CMSampleBuffer, of type: SCStreamOutputType) {
        guard type == .screen else { return }

        // Nada de filtrar quadro aqui.
        //
        // Já houve um `guard` neste ponto descartando tudo que não fosse `SCFrameStatus
        // .complete`, com a ideia de poupar o codificador dos quadros "nada mudou". Na
        // prática a transmissão ficou travada e lenta: este é o caminho de cada quadro, e
        // errar o julgamento aqui não custa desempenho — custa a aula inteira.
        //
        // O desperdício que aquilo tentava evitar já é tratado onde dá para medir: o
        // codificador descarta quadro novo enquanto o anterior não terminou, e o streamer
        // MJPEG só envia quando a sequência muda.
        frameReceiver?.didReceiveSampleBuffer(sampleBuffer)
    }
    
    public nonisolated func stream(_ stream: SCStream, didStopWithError error: Error) {
        // O texto do sistema não é para o usuário: vai só para o log.
        print("[ScreenCapture] captura parou: \(error.localizedDescription)")
        let erroDoSistema = "A captura da tela parou. Escolha a tela de novo e inicie a transmissão."
        Task { @MainActor in
            self.vigiaDaJanela?.cancel()
            self.vigiaDaJanela = nil

            // Quando o aplicativo da janela transmitida fecha, o ScreenCaptureKit para com
            // um genérico "Falha ao encontrar telas ou janelas para capturar". Dizer qual
            // janela sumiu e o que fazer é o que o anfitrião precisa ler.
            var reason = erroDoSistema
            if let fonte = self.selectedSource, let janela = fonte.scWindow,
               !Self.janelaExiste(janela.windowID) {
                reason = "A janela “\(SourceNaming.title(fonte))” foi fechada. "
                    + "Escolha outra tela ou janela e inicie a transmissão."
            }
            self.errorMessage = "A transmissão foi interrompida. \(reason)"
            self.isRecording = false
            self.stream = nil
            // Avisa quem controla a sessão: sem isto o app continuaria anunciando
            // "TRANSMITINDO AO VIVO" com a captura já morta.
            self.lifecycleObserver?.captureDidStopUnexpectedly(reason: reason)
        }
    }
}