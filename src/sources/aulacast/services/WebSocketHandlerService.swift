import Foundation
import Network
import CryptoKit

/// Servico responsavel pela negociacao (Handshake RFC 6455) e transmissao bidirecional de mensagens WebSocket.
public final class WebSocketHandlerService {
    public weak var chatObserver: ChatObserverProtocol?
    public weak var clientObserver: ClientObserverProtocol?
    public weak var presenceObserver: StudentPresenceObserverProtocol?
    public weak var handRaiseObserver: HandRaiseObserverProtocol?
    public weak var pollObserver: PollObserverProtocol?
    public weak var gameObserver: GameObserverProtocol?
    /// Pedido de envio de arquivo (`UPLOAD_REQUEST`): recebe (clientId, nome do participante, arquivo, bytes) e
    /// devolve o bilhete ou o motivo da recusa. Quem decide é o `UploadReceiverService`.
    public var aoPedirEnvio: ((_ clientId: String, _ nome: String, _ arquivo: String, _ tamanho: Int64) -> Result<String, RecusaDeEnvio>)?
    /// Retrato do recebimento (`enabled`, `maxBytes`), repetido no CONNECTED.
    private var recebimento: [String: Any] = ["enabled": false, "maxBytes": Int(UploadReceiverService.limitePadrao)]
    public var isChatEnabled: Bool {
        get { lock.lock(); defer { lock.unlock() }; return chatLiberado }
        set { lock.lock(); chatLiberado = newValue; lock.unlock() }
    }
    private var chatLiberado = true

    /// Desligado por padrão: mensagem de aluno continua privada com o professor
    /// (`sendChatMessage`, só para quem escreveu). Ligado, o CHAT_SEND do aluno usa
    /// `broadcastChatMessage` e chega para toda a turma.
    public var isStudentChatVisibleToClass: Bool {
        get { lock.lock(); defer { lock.unlock() }; return chatVisivelParaTurma }
        set { lock.lock(); chatVisivelParaTurma = newValue; lock.unlock() }
    }
    private var chatVisivelParaTurma = false

    private var activeConnections: [ObjectIdentifier: NWConnection] = [:]
    /// Um decodificador por conexão, cada um com seu buffer de bytes incompletos.
    private var decoders: [ObjectIdentifier: WebSocketFrameDecoder] = [:]
    /// Nome validado de cada aluno, pelo id da conexão.
    ///
    /// O remetente do chat sai daqui, e não do que o navegador
    /// manda em cada mensagem: antes um aluno podia escrever ao professor assinando como
    /// um colega (ou como "Professor") só trocando o campo `sender`.
    private var nomes: [String: String] = [:]
    /// Console de métricas dos alunos (METRICS_TABLE, DEBUG_INFO, `debugConsole`): só em build de
    /// depuração. A coleta em si é permanente. Os testes trocam o valor para cobrir os dois modos.
    public var consoleDeMetricas: Bool = MetricasDebug.consoleAtivo
    /// Fatos estáticos do servidor mandados no `DEBUG_INFO` (só com o console de métricas ativo).
    var infoDeDepuracao: (() -> [String: Any])?

    /// Último estado da transmissão anunciado à turma, repetido no CONNECTED. Começa em
    /// `idle` (sala de espera: ninguém transmitiu ainda).
    ///
    /// Sem isto, quem reconectava (ou entrava no meio da aula) com a transmissão pausada
    /// ou encerrada via o último quadro congelado como se a aula estivesse ao vivo.
    private var estadoDaTransmissao: [String: String] = ["stream": "idle"]
    /// Arquivos que a turma pode baixar, já no formato da mensagem. Vai também no
    /// CONNECTED: quem entra depois do professor compartilhar precisa ver a lista.
    private var arquivos: [[String: Any]] = []
    /// Mensagem fixada no topo do chat da turma, repetida no CONNECTED pelo mesmo motivo
    /// dos arquivos: quem entra no meio da aula precisa ver o link que o professor fixou.
    private var mensagemFixada: String?
    /// Retratos das enquetes abertas (ou da última encerrada), sem voto de ninguém, repetidos no CONNECTED.
    private var enquetes: [[String: Any]] = []
    /// Quando cada IP votou, para o limite de `POLL_VOTE` (por IP: reconectar não zera a conta).
    private var votosRecentes: [String: [Date]] = [:]
    /// No máximo 10 votos a cada 10 s por IP; o resto é ignorado.
    static let limiteDeVotos = (quantidade: 10, janela: TimeInterval(10))
    /// Teto do que um `POLL_VOTE` pode trazer (a enquete tem no máximo 6 opções).
    static let maxOpcoesNoVoto = 6
    static let maxTamanhoDeId = 64
    /// Jogadas do 21 por conexão: no máximo 30 a cada 10 s (uma rodada tem poucas jogadas; o resto é abuso).
    static let limiteDeJogadas = (quantidade: 30, janela: TimeInterval(10))
    private var jogadasRecentes: [String: [Date]] = [:]
    private let lock = NSLock()
    /// Medições que cada aluno faz do próprio vídeo (`METRICS`), mostradas à turma no `METRICS_TABLE`.
    public let metricas: StudentMetricsBook
    /// Eventos de aluno para o arquivo da sessão (entrada, saida, visibilidade, EVENT do navegador).
    public var onEvento: ((_ tipo: String, _ dados: [String: Any]) -> Void)?

    /// O que se sabe de cada conexão para o arquivo da sessão: IP, quando entrou e o navegador
    /// (cabeçalho do handshake; o `ENV` depois o refina). Removido com a conexão.
    private struct InfoDaConexao {
        let ip: String
        let desde: Date
        var userAgent: String?
    }
    private var infoDaConexao: [String: InfoDaConexao] = [:]
    /// Alunos identificados cuja `entrada` ainda não foi escrita (espera o `ENV` por um instante).
    private var entradaPendente: Set<String> = []
    static let esperaDoAmbiente: TimeInterval = 0.75

    /// Última vez que cada conexão mandou alguma coisa, e o aluno a que ela pertence.
    ///
    /// Um notebook que dorme ou sai do Wi-Fi não manda FIN: sem prazo, a conexão ficava
    /// aberta para sempre e o aluno virava um fantasma na lista, ao lado da entrada nova
    /// dele.
    private var ultimaAtividade: [ObjectIdentifier: Date] = [:]
    private var alunoDaConexao: [ObjectIdentifier: String] = [:]
    private var vigia: DispatchSourceTimer?

    /// O navegador manda PING a cada 10 s; três batidas perdidas são conexão morta.
    public static let tempoMaximoOcioso: TimeInterval = 30

    /// Teto de payload por frame. O cliente só envia JSON curto (chat, identificação, mão);
    /// qualquer coisa maior é erro ou abuso e não deve virar alocação gigante.
    private static let maxPayloadBytes = 1 << 20 // 1 MB

    /// Limites do que aparece na tela do professor. O navegador já corta antes, mas um
    /// cliente adulterado mandava 900 KB de chat e o painel tentava desenhar tudo.
    public static let maxNameLength = 40
    public static let maxChatLength = 1000

    public init(metricas: StudentMetricsBook = StudentMetricsBook()) {
        self.metricas = metricas
        let vigia = DispatchSource.makeTimerSource(queue: .global(qos: .utility))
        vigia.schedule(deadline: .now() + 10, repeating: 10)
        vigia.setEventHandler { [weak self] in self?.derrubarOciosas() }
        vigia.resume()
        self.vigia = vigia
    }

    deinit {
        vigia?.cancel()
    }

    private func derrubarOciosas() {
        let limite = Date().addingTimeInterval(-Self.tempoMaximoOcioso)
        lock.lock()
        let mortas = ultimaAtividade.filter { $0.value < limite }.compactMap { item -> (ObjectIdentifier, NWConnection, String)? in
            guard let conexao = activeConnections[item.key], let aluno = alunoDaConexao[item.key] else { return nil }
            return (item.key, conexao, aluno)
        }
        lock.unlock()

        for (id, conexao, aluno) in mortas {
            print("[WebSocket] Conexão sem sinal há \(Int(Self.tempoMaximoOcioso)) s; encerrando.")
            removeConnection(id: id, clientId: aluno, motivo: "sem sinal por \(Int(Self.tempoMaximoOcioso)) s")
            conexao.cancel()
        }
    }

    /// Realiza o Handshake HTTP 101 Switching Protocols com a chave Sec-WebSocket-Key
    public func handleHandshake(connection: NWConnection, request: String) -> Bool {
        guard let clientKey = extractHeader("Sec-WebSocket-Key", from: request), !clientKey.isEmpty else {
            print("[WebSocket Warning] Cabecalho Sec-WebSocket-Key nao encontrado na requisicao.")
            // Responder e fechar: antes a conexão ficava aberta sem resposta nenhuma, e
            // qualquer um na rede podia empilhar sockets até esgotar os descritores do app.
            let recusa = "HTTP/1.1 400 Bad Request\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"
            connection.send(content: Data(recusa.utf8), completion: .contentProcessed({ _ in
                connection.cancel()
            }))
            return false
        }

        let acceptKey = calculateAcceptKey(for: clientKey)

        let response = "HTTP/1.1 101 Switching Protocols\r\n" +
                       "Upgrade: websocket\r\n" +
                       "Connection: Upgrade\r\n" +
                       "Sec-WebSocket-Accept: \(acceptKey)\r\n\r\n"

        connection.send(content: Data(response.utf8), completion: .contentProcessed({ error in
            if let error = error {
                print("[WebSocket Error] Falha ao enviar Handshake: \(error)")
            }
        }))

        // Registra a conexao ativa
        let id = ObjectIdentifier(connection)
        lock.lock()
        activeConnections[id] = connection
        ultimaAtividade[id] = Date()
        lock.unlock()

        // Extrai o IP do cliente
        var clientIp = "192.168.0.x"
        if case .hostPort(let host, _) = connection.endpoint {
            clientIp = "\(host)"
        }

        let connectedClient = ConnectedClient(name: "Aluno-\(String(clientIp.suffix(4)))", ipAddress: clientIp)
        let cabecalhoUA = extractHeader("User-Agent", from: request).map { String($0.prefix(200)) }
        lock.lock()
        alunoDaConexao[id] = connectedClient.id
        let ipLimpo = clientIp.split(separator: "%").first.map(String.init) ?? clientIp
        infoDaConexao[connectedClient.id] = InfoDaConexao(ip: ipLimpo, desde: Date(), userAgent: cabecalhoUA)
        lock.unlock()
        clientObserver?.didClientConnect(connectedClient)

        // Envia mensagem de boas-vindas CONNECTED com o estado atual do chat. Sem isto, quem
        // entra (ou reconecta) no meio da aula com o chat já desligado veria o campo liberado
        // e só descobriria o bloqueio ao ver a mensagem sumir — e o mesmo vale para
        // `chatVisibleToClass`: sem ele no CONNECTED, quem entra depois do professor ligar a
        // visibilidade via o aviso fixo do chat com a versão errada até a próxima mudança.
        lock.lock()
        let boasVindas = payloadDeBoasVindas()
        lock.unlock()
        let welcomeDict: [String: Any] = [
            "type": "CONNECTED",
            "payload": boasVindas
        ]
        if let welcomeJSON = Self.serializar(welcomeDict) {
            sendTextFrame(connection: connection, text: welcomeJSON)
        }
        // Só depuração: fatos estáticos do servidor para o painel de depuração do aluno, uma vez por conexão.
        if consoleDeMetricas, let info = infoDeDepuracao?(),
           let json = Self.serializar(["type": "DEBUG_INFO", "payload": info]) {
            sendTextFrame(connection: connection, text: json)
        }

        // Inicia escuta continua de frames WebSocket nessa conexao.
        // A identidade usada daqui pra frente é o id da conexão: o nome exibido pode mudar
        // quando o aluno digitar o dele, sem virar um registro novo na lista do professor.
        listenForFrames(
            connection: connection,
            clientId: connectedClient.id,
            fallbackName: connectedClient.name,
            connectionId: id
        )
        return true
    }

    /// Serializa uma mensagem de chat no formato esperado pelo cliente web.
    private func chatMessageJSON(_ message: ChatMessage) -> String? {
        let jsonDict: [String: Any] = [
            "type": "CHAT_MESSAGE",
            "payload": [
                "sender": message.sender,
                "text": message.text,
                "isProf": message.isProf
            ]
        ]

        guard let data = try? JSONSerialization.data(withJSONObject: jsonDict) else { return nil }
        return String(data: data, encoding: .utf8)
    }

    /// Transmite uma mensagem de chat para todos os clientes web conectados.
    /// Usado apenas para mensagens do professor — as dos alunos não circulam pela turma.
    public func broadcastChatMessage(_ message: ChatMessage) {
        guard let jsonString = chatMessageJSON(message) else { return }

        lock.lock()
        let connections = Array(activeConnections.values)
        lock.unlock()

        for conn in connections {
            sendTextFrame(connection: conn, text: jsonString)
        }
    }

    /// Devolve a mensagem apenas para quem a enviou, para que o aluno veja o próprio texto
    /// no histórico sem que ele chegue aos colegas.
    private func sendChatMessage(_ message: ChatMessage, to connection: NWConnection) {
        guard let jsonString = chatMessageJSON(message) else { return }
        sendTextFrame(connection: connection, text: jsonString)
    }

    /// Transmite uma mensagem de controle para todos os clientes web conectados.
    public func broadcastControlMessage(type: String, payload: [String: String]? = nil) {
        registrarEstado(type: type, payload: payload)

        var jsonDict: [String: Any] = ["type": type]
        if let payload = payload {
            jsonDict["payload"] = payload
        }

        guard let data = try? JSONSerialization.data(withJSONObject: jsonDict),
              let jsonString = String(data: data, encoding: .utf8) else { return }

        lock.lock()
        let connections = Array(activeConnections.values)
        lock.unlock()

        for conn in connections {
            sendTextFrame(connection: conn, text: jsonString)
        }
    }

    private func registrarEstado(type: String, payload: [String: String]?) {
        let novo: [String: String]
        switch type {
        case "STREAM_STARTED", "STREAM_RESUMED": novo = ["stream": "live"]
        case "STREAM_PAUSED": novo = ["stream": "paused"]
        case "STREAM_ENDED": novo = ["stream": "ended", "reason": payload?["reason"] ?? ""]
        default: return
        }
        lock.lock()
        estadoDaTransmissao = novo
        lock.unlock()
    }

    /// Guarda a lista de arquivos e manda a lista nova a toda a turma.
    public func anunciarArquivos(_ lista: [SharedFile]) {
        let itens: [[String: Any]] = lista.map {
            ["id": $0.id, "name": $0.name, "size": $0.size]
        }
        lock.lock()
        arquivos = itens
        let conexoes = Array(activeConnections.values)
        lock.unlock()

        let mensagem: [String: Any] = ["type": "FILES", "payload": ["files": itens]]
        guard let dados = try? JSONSerialization.data(withJSONObject: mensagem),
              let texto = String(data: dados, encoding: .utf8) else { return }
        for conexao in conexoes {
            sendTextFrame(connection: conexao, text: texto)
        }
    }

    /// Fixa (ou, com `nil`, desafixa) a mensagem do topo do chat e avisa toda a turma.
    ///
    /// O texto vai pelo `JSONSerialization`, e não montado à mão como as mensagens curtas
    /// daqui: o professor fixa um link ou um recado com aspas e quebras de linha, e uma
    /// aspa sem escape quebrava o JSON e a página do aluno descartava a mensagem.
    public func fixarMensagem(_ texto: String?) {
        lock.lock()
        mensagemFixada = texto
        let conexoes = Array(activeConnections.values)
        lock.unlock()

        let mensagem: [String: Any] = [
            "type": "CHAT_PINNED",
            "payload": ["text": texto ?? NSNull()] as [String: Any]
        ]
        guard let json = Self.serializar(mensagem) else { return }
        for conexao in conexoes {
            sendTextFrame(connection: conexao, text: json)
        }
    }

    public func anunciarEnquete(_ snapshot: [String: Any]?) { anunciarEnquetes(snapshot.map { [$0] } ?? []) }

    /// Guarda os retratos das enquetes para o CONNECTED (lista vazia limpa).
    public func anunciarEnquetes(_ snapshots: [[String: Any]]) {
        lock.lock()
        enquetes = snapshots
        lock.unlock()
    }

    /// Manda uma mensagem de enquete a todas as conexões ou só às do `clientId`. Quem ainda não se
    /// identificou também recebe a abertura (só vê a pergunta; não consegue votar).
    public func enviarEnquete(type: String, payload: [String: Any], clientId: String?) {
        lock.lock()
        let conexoes = activeConnections.filter { clientId == nil || alunoDaConexao[$0.key] == clientId }.map(\.value)
        lock.unlock()
        guard !conexoes.isEmpty, let json = Self.serializar(["type": type, "payload": payload]) else { return }
        conexoes.forEach { sendTextFrame(connection: $0, text: json) }
    }

    /// Conta o voto na janela do IP da conexão (sem IP conhecido, do próprio `clientId`) e diz se ainda cabe.
    public func permitirVoto(clientId: String, agora: Date = Date()) -> Bool {
        lock.lock()
        let ip = infoDaConexao[clientId]?.ip ?? clientId
        lock.unlock()
        return permitirVoto(ip: ip, agora: agora)
    }

    /// O(10) por chamada; chaves sem voto na janela são podadas, então o mapa não cresce sem fim.
    public func permitirVoto(ip: String, agora: Date) -> Bool {
        lock.lock()
        defer { lock.unlock() }
        let limite = Self.limiteDeVotos
        if votosRecentes.count > 256 {
            votosRecentes = votosRecentes.filter { $0.value.contains { agora.timeIntervalSince($0) < limite.janela } }
        }
        var recentes = (votosRecentes[ip] ?? []).filter { agora.timeIntervalSince($0) < limite.janela }
        guard recentes.count < limite.quantidade else { votosRecentes[ip] = recentes; return false }
        recentes.append(agora)
        votosRecentes[ip] = recentes
        return true
    }

    /// Guarda o retrato do recebimento para o CONNECTED.
    public func anunciarRecebimento(_ retrato: [String: Any]) {
        lock.lock()
        recebimento = retrato
        lock.unlock()
    }

    /// Conta a jogada na janela da conexão e diz se ainda cabe. O(30).
    public func permitirJogada(clientId: String, agora: Date = Date()) -> Bool {
        lock.lock()
        defer { lock.unlock() }
        let limite = Self.limiteDeJogadas
        if jogadasRecentes.count > 256 {
            jogadasRecentes = jogadasRecentes.filter { $0.value.contains { agora.timeIntervalSince($0) < limite.janela } }
        }
        var recentes = (jogadasRecentes[clientId] ?? []).filter { agora.timeIntervalSince($0) < limite.janela }
        guard recentes.count < limite.quantidade else { jogadasRecentes[clientId] = recentes; return false }
        recentes.append(agora)
        jogadasRecentes[clientId] = recentes
        return true
    }

    /// O professor abaixou a mão do aluno: avisa só a conexão dele, para o ícone da mão
    /// sumir da tela do aluno. Se ele já saiu, não há a quem avisar.
    public func abaixarMao(clientId: String) {
        lock.lock()
        let conexao = alunoDaConexao.first { $0.value == clientId }.flatMap { activeConnections[$0.key] }
        lock.unlock()

        guard let conexao else { return }
        sendTextFrame(connection: conexao, text: "{\"type\":\"HAND_LOWERED\"}")
    }

    /// Serializa uma mensagem para o navegador. Sem escapar a barra: o link fixado chega
    /// como "https://…", e não "https:\/\/…" (válido, mas ilegível em quem inspeciona).
    static func serializar(_ mensagem: [String: Any]) -> String? {
        guard let dados = try? JSONSerialization.data(withJSONObject: mensagem, options: [.withoutEscapingSlashes]) else {
            return nil
        }
        return String(data: dados, encoding: .utf8)
    }

    /// Volta ao estado de uma sessão nova (servidor parado e religado).
    /// Payload do CONNECTED. Chamar com `lock` tomado. `metricas` vale em todo build (o navegador
    /// reporta em silêncio); `debugConsole` só quando o console de métricas está ativo (ADR-006).
    public func payloadDeBoasVindas() -> [String: Any] {
        var boasVindas: [String: Any] = estadoDaTransmissao
        boasVindas["chatEnabled"] = chatLiberado
        boasVindas["chatVisibleToClass"] = chatVisivelParaTurma
        boasVindas["files"] = arquivos
        boasVindas["metricas"] = "true"
        if consoleDeMetricas { boasVindas["debugConsole"] = "true" }
        // Sem fixada, o campo não vai: o cliente trata ausência como "nada fixado".
        if let mensagemFixada { boasVindas["pinned"] = mensagemFixada }
        // `polls` leva todas; `poll` (a mais nova) segue para quem só conhece uma.
        if let primeira = enquetes.first { boasVindas["poll"] = primeira; boasVindas["polls"] = enquetes }
        boasVindas["upload"] = recebimento
        return boasVindas
    }

    public func reset() {
        lock.lock()
        estadoDaTransmissao = ["stream": "idle"]
        enquetes = []
        votosRecentes.removeAll()
        jogadasRecentes.removeAll()
        infoDaConexao.removeAll()
        entradaPendente.removeAll()
        lock.unlock()
        metricas.removerTudo()
    }

    /// Manda `METRICS_TABLE` à turma: o resumo do servidor e uma linha por aluno. Devolve as
    /// linhas (para o log do professor). Não envia sem clientes, nem quando não há o que mostrar.
    @discardableResult
    public func broadcastMetricsTable(resumo: [String: Any]) -> [[String: Any]] {
        lock.lock()
        let conexoes = Array(activeConnections.values)
        let copiaNomes = nomes
        lock.unlock()
        let linhas = metricas.linhas(nomes: copiaNomes)
        guard consoleDeMetricas else { return linhas }
        let alunosComVideo = resumo["alunos"] as? Int ?? 0
        guard !conexoes.isEmpty, !(linhas.isEmpty && alunosComVideo == 0) else { return linhas }

        var payload = resumo
        payload["rows"] = linhas
        guard let json = Self.serializar(["type": "METRICS_TABLE", "payload": payload]) else { return linhas }
        conexoes.forEach { sendTextFrame(connection: $0, text: json) }
        return linhas
    }

    // MARK: - Arquivo da sessão (permanente)

    private func agendarEntrada(clientId: String) {
        lock.lock()
        entradaPendente.insert(clientId)
        lock.unlock()
        DispatchQueue.global(qos: .utility).asyncAfter(deadline: .now() + Self.esperaDoAmbiente) { [weak self] in
            self?.emitirEntrada(clientId: clientId)
        }
    }

    /// Escreve a linha `entrada` uma única vez (idempotente): quando o `ENV` chega, ao fim da
    /// espera, ou antes da `saida`, o que vier primeiro.
    private func emitirEntrada(clientId: String) {
        lock.lock()
        guard entradaPendente.remove(clientId) != nil, let nome = nomes[clientId] else { lock.unlock(); return }
        let info = infoDaConexao[clientId]
        lock.unlock()
        let amb = metricas.ambiente(clientId: clientId)
        var dados: [String: Any] = ["nome": nome, "ip": info?.ip ?? NSNull(), "userAgent": info?.userAgent ?? NSNull()]
        dados["plataforma"] = amb?.plataforma ?? NSNull()
        dados["telaLarg"] = amb?.telaLarg ?? NSNull()
        dados["telaAlt"] = amb?.telaAlt ?? NSNull()
        dados["dpr"] = amb?.dpr ?? NSNull()
        dados["idioma"] = amb?.idioma ?? NSNull()
        dados["conexaoTipo"] = amb?.conexao?.tipo ?? NSNull()
        dados["conexaoDownlinkMbps"] = amb?.conexao?.downlinkMbps ?? NSNull()
        dados["conexaoRttMs"] = amb?.conexao?.rttMs ?? NSNull()
        onEvento?("entrada", dados)
    }

    /// Escreve já as `entrada` que ainda esperam o `ENV` (o servidor vai parar).
    func descarregarEntradas() {
        lock.lock()
        let pendentes = Array(entradaPendente)
        lock.unlock()
        pendentes.forEach(emitirEntrada)
    }

    /// Uma linha `aluno` plana por aluno identificado (ordenada por nome, no máximo `maxLinhas`),
    /// com o que o navegador reportou e o que o servidor mediu pelo IP. O(n log n) nos alunos.
    func linhasDeAluno(conexoes: [MedidaDeConexao]) -> [[String: Any]] {
        lock.lock()
        let copiaNomes = nomes
        let ips = infoDaConexao.mapValues(\.ip)
        lock.unlock()
        let relatorios = metricas.relatorios(nomes: copiaNomes)
        let alunosComIP = ips.filter { copiaNomes[$0.key] != nil }
        let srv = StreamAttribution.atribuir(alunos: alunosComIP, conexoes: conexoes)
        return copiaNomes.sorted { $0.value < $1.value }.prefix(StudentMetricsBook.maxLinhas).map { id, nome in
            MetricsFileLogger.linhaDeAluno(nome: nome, relatorio: relatorios[id]?.relatorio,
                                           reportadoHa: relatorios[id]?.reportadoHa, srv: srv[id])
        }
    }

    /// O nome aceito no IDENTIFY, ou `nil` se a conexão ainda não se identificou.
    private func nomeValidado(_ clientId: String) -> String? {
        lock.lock()
        defer { lock.unlock() }
        return nomes[clientId]
    }

    private func nomeIdentificado(_ clientId: String, senão fallbackName: String) -> String {
        lock.lock()
        defer { lock.unlock() }
        return nomes[clientId] ?? fallbackName
    }

    /// Busca um cabecalho HTTP de forma estritamente case-insensitive
    private func extractHeader(_ headerName: String, from request: String) -> String? {
        let lines = request.components(separatedBy: "\r\n")
        for line in lines {
            let parts = line.split(separator: ":", maxSplits: 1).map { $0.trimmingCharacters(in: .whitespaces) }
            if parts.count == 2 && parts[0].caseInsensitiveCompare(headerName) == .orderedSame {
                return parts[1]
            }
        }
        return nil
    }

    /// Escuta continua de frames WebSocket
    private func listenForFrames(
        connection: NWConnection,
        clientId: String,
        fallbackName: String,
        connectionId: ObjectIdentifier
    ) {
        connection.receive(minimumIncompleteLength: 2, maximumLength: 65536) { [weak self] data, _, isComplete, error in
            guard let self = self else { return }

            // Bytes que chegam junto com o fim da conexão ainda são mensagens válidas.
            if error == nil, let data = data, !data.isEmpty {
                self.consumeFrames(
                    newBytes: data,
                    connection: connection,
                    clientId: clientId,
                    fallbackName: fallbackName,
                    connectionId: connectionId
                )
            }

            if isComplete || error != nil {
                // Cancelar é o que devolve o socket ao sistema. Só remover o registro deixava
                // a conexão em CLOSE_WAIT até o app fechar — uma por aluno que fechou a tampa
                // do notebook ou matou o navegador sem mandar CLOSE.
                self.removeConnection(id: connectionId, clientId: clientId, motivo: error != nil ? "erro" : "fechou a aba")
                connection.cancel()
                return
            }

            // Se o frame recebido acabou de encerrar a conexão (CLOSE ou frame malformado),
            // não vale voltar a escutar: essa escuta falharia em seguida e o aluno seria
            // anunciado como desconectado uma segunda vez.
            guard self.isActive(connectionId) else { return }

            self.listenForFrames(
                connection: connection,
                clientId: clientId,
                fallbackName: fallbackName,
                connectionId: connectionId
            )
        }
    }

    private func isActive(_ id: ObjectIdentifier) -> Bool {
        lock.lock()
        defer { lock.unlock() }
        return activeConnections[id] != nil
    }

    /// Encerra o registro da conexão e avisa o professor — uma única vez.
    ///
    /// A mesma queda chega por dois caminhos (o frame de CLOSE e, logo depois, a falha da
    /// escuta): avisar em ambos tirava o aluno da lista duas vezes.
    private func removeConnection(id: ObjectIdentifier, clientId: String, motivo: String) {
        emitirEntrada(clientId: clientId)
        lock.lock()
        let estavaAtiva = activeConnections.removeValue(forKey: id) != nil
        let nomeQueSaiu = nomes[clientId]
        // Sem isto, o buffer de recepção da conexão ficaria retido até o app fechar.
        decoders.removeValue(forKey: id)
        nomes.removeValue(forKey: clientId)
        metricas.remover(clientId: clientId)
        ultimaAtividade.removeValue(forKey: id)
        alunoDaConexao.removeValue(forKey: id)
        let info = infoDaConexao.removeValue(forKey: clientId)
        entradaPendente.remove(clientId)
        lock.unlock()

        guard estavaAtiva else { return }
        if let nomeQueSaiu {
            var dados: [String: Any] = ["nome": nomeQueSaiu, "motivo": motivo]
            if let info {
                dados["ip"] = info.ip
                dados["duracaoS"] = Int(Date().timeIntervalSince(info.desde))
            }
            onEvento?("saida", dados)
        }
        clientObserver?.didClientDisconnect(clientId: clientId)
    }

    /// Acumula os bytes recebidos e consome todos os frames completos disponíveis.
    ///
    /// O TCP não respeita fronteira de mensagem: uma leitura pode trazer dois frames colados
    /// (um PING junto de uma mensagem de chat, por exemplo) ou apenas metade de um. Tratar
    /// cada leitura como se fosse exatamente um frame descartava mensagens em silêncio.
    private func consumeFrames(
        newBytes: Data,
        connection: NWConnection,
        clientId: String,
        fallbackName: String,
        connectionId: ObjectIdentifier
    ) {
        lock.lock()
        if activeConnections[connectionId] != nil {
            ultimaAtividade[connectionId] = Date()
        }
        let decoder = decoders[connectionId] ?? {
            let novo = WebSocketFrameDecoder(maxPayloadBytes: Self.maxPayloadBytes, exigirMascara: true)
            decoders[connectionId] = novo
            return novo
        }()
        lock.unlock()

        let resultado = decoder.consume(newBytes)

        var encerrar = false
        var respostaDeClose: Data?

        switch resultado {
        case .protocolViolation:
            encerrar = true

        case .frames(let frames):
            for frame in frames {
                if frame.isClose {
                    encerrar = true
                    // Devolve o CLOSE (com o código recebido) antes de fechar, como pede a
                    // RFC 6455: sem isso o navegador registra uma queda anormal (1006).
                    respostaDeClose = WebSocketFrameEncoder.closeFrame(payload: frame.payload.prefix(2))
                    break
                }
                if frame.isPing {
                    // Ping de controle pede pong de controle com o mesmo payload (RFC 6455).
                    // Responder com um frame de texto fazia o navegador tratar a resposta
                    // como mensagem da aula, e o ping do proxy nunca era de fato respondido.
                    connection.send(
                        content: WebSocketFrameEncoder.pongFrame(payload: frame.payload),
                        completion: .contentProcessed({ _ in })
                    )
                } else if frame.isText, let jsonString = String(data: frame.payload, encoding: .utf8) {
                    processClientJSON(
                        jsonString,
                        clientId: clientId,
                        fallbackName: fallbackName,
                        connection: connection
                    )
                }
            }
        }

        if encerrar {
            removeConnection(id: connectionId, clientId: clientId, motivo: respostaDeClose != nil ? "fechou a aba" : "erro")
            if let respostaDeClose {
                connection.send(content: respostaDeClose, completion: .contentProcessed({ _ in
                    connection.cancel()
                }))
            } else {
                connection.cancel()
            }
        }
    }

    /// Processa comandos recebidos em formato JSON do cliente web
    public func processClientJSON(
        _ jsonString: String,
        clientId: String,
        fallbackName: String,
        connection: NWConnection
    ) {
        guard let data = jsonString.data(using: .utf8),
              let json = try? JSONSerialization.jsonObject(with: data) as? [String: Any],
              let type = json["type"] as? String else { return }

        let payloadDict = json["payload"] as? [String: Any]

        switch type {
        case "RAISE_HAND":
            // Só vale para quem já passou pelo IDENTIFY: a mão aparece na lista do professor
            // com o nome do aluno, e antes disso não há nome validado para mostrar. Vinda de
            // outra conexão, a mensagem é ignorada sem derrubar ninguém.
            guard let nome = nomeValidado(clientId) else { return }
            guard let ativa = payloadDict?["active"] as? Bool else { return }

            // O nome vem do IDENTIFY já validado, não de um campo da mensagem: aceitá-lo
            // pulava a validação e deixava levantar a mão em nome de um colega.
            handRaiseObserver?.didToggleHandRaise(clientId: clientId, displayName: nome, isRaised: ativa)

            let ack: [String: Any] = ["type": "RAISE_HAND_ACK", "payload": ["active": ativa]]
            if let json = Self.serializar(ack) {
                sendTextFrame(connection: connection, text: json)
            }

        case "CHAT_SEND":
            guard isChatEnabled else { return }
            let text = (payloadDict?["text"] as? String) ?? ""
            let sender = nomeIdentificado(clientId, senão: fallbackName)

            let trimmedText = String(
                text.trimmingCharacters(in: .whitespacesAndNewlines).prefix(Self.maxChatLength)
            )
            if !trimmedText.isEmpty {
                let chatMsg = ChatMessage(sender: sender, text: trimmedText, isProf: false)

                // A mensagem do aluno sempre alimenta a lista do professor. Por padrão ela é
                // privada: vai só para o app do professor e volta apenas para quem escreveu
                // (retransmiti-la à turma transformava o chat em conversa paralela durante a
                // aula). Com `isStudentChatVisibleToClass` ligado, o professor decidiu que os
                // alunos podem se ver: usa `broadcastChatMessage`, que já manda para todas as
                // conexões (inclusive a de quem escreveu), então não soma com `sendChatMessage`
                // — duplicaria a mensagem de quem enviou.
                chatObserver?.didReceiveChatMessage(chatMsg)
                if isStudentChatVisibleToClass {
                    broadcastChatMessage(chatMsg)
                } else {
                    sendChatMessage(chatMsg, to: connection)
                }
            }

        case "POLL_VOTE":
            // Só de quem tem nome validado e dentro do limite. Formato conferido aqui; JSON torto,
            // tipos errados ou listas grandes são ignorados sem derrubar ninguém. As regras da enquete
            // (aberta, id, opções da enquete, quantidade) são do EnqueteManagerService.
            guard nomeValidado(clientId) != nil, permitirVoto(clientId: clientId),
                  let id = payloadDict?["id"] as? String, !id.isEmpty, id.count <= Self.maxTamanhoDeId,
                  let opcoes = payloadDict?["options"] as? [String],
                  !opcoes.isEmpty, opcoes.count <= Self.maxOpcoesNoVoto,
                  opcoes.allSatisfy({ !$0.isEmpty && $0.count <= Self.maxTamanhoDeId }) else { return }
            pollObserver?.didReceivePollVote(clientId: clientId, pollId: id, options: opcoes)

        case "GAME_JOIN", "GAME_LEAVE", "GAME_BET", "GAME_ACTION":
            // Só de quem tem nome validado e dentro do limite. As regras (mesa, vez, saldo) são do JogoManagerService.
            guard nomeValidado(clientId) != nil, permitirJogada(clientId: clientId) else { return }
            let valor = payloadDict?["amount"] as? Int
            let acao = payloadDict?["action"] as? String
            if let v = valor, !(0...1_000_000).contains(v) { return }
            if let a = acao, !["hit", "stand", "double"].contains(a) { return }
            gameObserver?.didReceiveGameMessage(clientId: clientId, type: type, amount: valor, action: acao)

        case "UPLOAD_REQUEST":
            // Só de quem tem nome validado e dentro do limite. O tamanho e o nome são conferidos de novo no serviço.
            guard let nome = nomeValidado(clientId), permitirJogada(clientId: clientId),
                  let arquivo = payloadDict?["name"] as? String, !arquivo.isEmpty, arquivo.count <= 512,
                  let tamanho = (payloadDict?["size"] as? NSNumber)?.int64Value, tamanho >= 0 else { return }
            let resposta: [String: Any]
            switch aoPedirEnvio?(clientId, nome, arquivo, tamanho) ?? .failure(.desligado) {
            case .success(let bilhete): resposta = ["token": bilhete]
            case .failure(let motivo):
                let limite = (recebimento["maxBytes"] as? Int).map(Int64.init) ?? UploadReceiverService.limitePadrao
                resposta = ["reason": motivo.rawValue, "message": motivo.mensagem(limiteBytes: limite)]
            }
            if let json = Self.serializar(["type": resposta["token"] == nil ? "UPLOAD_REJECTED" : "UPLOAD_READY", "payload": resposta]) {
                sendTextFrame(connection: connection, text: json)
            }

        case "IDENTIFY":
            let nome = (payloadDict?["name"] as? String)?
                .trimmingCharacters(in: .whitespacesAndNewlines) ?? ""

            // Revalida no servidor: confiar só na checagem do navegador deixaria a lista
            // da turma aceitar qualquer coisa vinda de um cliente adulterado.
            guard nome.count >= 2 else {
                let motivo = nome.isEmpty ? "Digite seu nome para entrar" : "Digite pelo menos 2 letras"
                let recusaJSON = "{\"type\":\"IDENTIFY_REJECTED\",\"payload\":{\"reason\":\"\(motivo)\"}}"
                sendTextFrame(connection: connection, text: recusaJSON)
                return
            }
            guard nome.count <= Self.maxNameLength else {
                let recusaJSON = "{\"type\":\"IDENTIFY_REJECTED\",\"payload\":{\"reason\":\"Use até \(Self.maxNameLength) caracteres\"}}"
                sendTextFrame(connection: connection, text: recusaJSON)
                return
            }

            lock.lock()
            nomes[clientId] = nome
            lock.unlock()

            presenceObserver?.didIdentifyStudent(clientId: clientId, name: nome)
            agendarEntrada(clientId: clientId)
            sendTextFrame(connection: connection, text: "{\"type\":\"IDENTIFY_ACCEPTED\"}")

        case "PRESENCE":
            let visivel = (payloadDict?["visible"] as? Bool) ?? true
            presenceObserver?.didChangeWatching(clientId: clientId, isWatching: visivel)
            if let nome = nomeValidado(clientId) { onEvento?("visibilidade", ["nome": nome, "visivel": visivel]) }

        case "METRICS":
            // Só de quem tem nome validado: a linha aparece com o nome para a turma toda.
            guard nomeValidado(clientId) != nil else { return }
            metricas.registrar(clientId: clientId, payload: payloadDict)

        case "ENV":
            guard nomeValidado(clientId) != nil,
                  let amb = metricas.registrarAmbiente(clientId: clientId, payload: payloadDict) else { return }
            lock.lock()
            if let ua = amb.userAgent { infoDaConexao[clientId]?.userAgent = ua }
            lock.unlock()
            if let ua = amb.userAgent { presenceObserver?.didReceiveEnvironment(clientId: clientId, userAgent: ua) }
            emitirEntrada(clientId: clientId)

        case "EVENT":
            guard let nome = nomeValidado(clientId),
                  let evento = metricas.registrarEvento(clientId: clientId, payload: payloadDict) else { return }
            var dados = evento.dados
            dados["nome"] = nome
            onEvento?(evento.tipo, dados)

        case "PING":
            sendPong(connection: connection)

        default:
            break
        }
    }

    /// Envia resposta Pong
    private func sendPong(connection: NWConnection) {
        let pongJSON = "{\"type\":\"PONG\"}"
        sendTextFrame(connection: connection, text: pongJSON)
    }

    /// Envia mensagem de texto codificada em frame WebSocket (servidor -> cliente sem mascara)
    public func sendTextFrame(connection: NWConnection, text: String) {
        connection.send(
            content: WebSocketFrameEncoder.textFrame(text),
            completion: .contentProcessed({ _ in })
        )
    }

    private func calculateAcceptKey(for clientKey: String) -> String {
        let magic = clientKey + "258EAFA5-E914-47DA-95CA-C5AB0DC85B11"
        let digest = Insecure.SHA1.hash(data: Data(magic.utf8))
        return Data(digest).base64EncodedString()
    }
}