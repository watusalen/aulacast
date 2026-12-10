import Foundation
import Network

/// Arquivo que um participante enviou ao anfitrião (ADR-013).
public struct ArquivoRecebido: Identifiable, Hashable {
    public let id: String
    /// Nome com que foi gravado (já limpo, sem repetir um existente).
    public let nome: String
    /// Quem enviou, como aparece na lista de presença.
    public let de: String
    public let url: URL
    public let tamanho: Int64
    public let recebidoEm: Date

    public init(id: String = UUID().uuidString, nome: String, de: String, url: URL, tamanho: Int64, recebidoEm: Date = Date()) {
        self.id = id
        self.nome = nome
        self.de = de
        self.url = url
        self.tamanho = tamanho
        self.recebidoEm = recebidoEm
    }
}

/// Um envio em curso, para o anfitrião ver "Recebendo… 62%". `andando == false` avisa que acabou (ou falhou).
public struct EnvioEmAndamento: Identifiable, Equatable {
    public let id: String
    public let de: String
    public let nome: String
    public let tamanho: Int64
    public var recebidos: Int64
    public var andando: Bool
    public var fracao: Double { tamanho > 0 ? min(1, Double(recebidos) / Double(tamanho)) : 0 }
}

/// Por que um pedido de envio foi recusado (o texto já vai para o participante).
public enum RecusaDeEnvio: String, Error, Equatable {
    case desligado, grande, vazio, nomeInvalido, ocupado, jaEnviando

    public func mensagem(limiteBytes: Int64) -> String {
        switch self {
        case .desligado: return "O anfitrião não está recebendo arquivos agora"
        case .grande: return "O arquivo passa do limite de \(UploadReceiverService.formatar(limiteBytes))"
        case .vazio: return "O arquivo está vazio"
        case .nomeInvalido: return "Esse nome de arquivo não pode ser usado"
        case .ocupado: return "Muitos envios ao mesmo tempo. Tente de novo em instantes"
        case .jaEnviando: return "Você já tem um envio em andamento"
        }
    }
}

/// Recebe arquivos dos participantes (ADR-013). Duas etapas: o pedido (pelo WebSocket, já com o nome
/// validado) devolve um bilhete de uso único; o `POST /upload/<bilhete>` traz o corpo, gravado em disco
/// aos poucos (nunca inteiro na memória) e jogado fora se passar do tamanho combinado.
/// O servidor nunca confia no navegador: nome, tamanho e destino são conferidos aqui.
public final class UploadReceiverService {
    public static let limitePadrao: Int64 = 10_000_000
    public static let limitesPermitidos: [Int64] = [10, 25, 50, 100, 200, 500].map { $0 * 1_000_000 }
    public static let rotaDoEnvio = "/upload/"
    public static let maxEnviosSimultaneos = 4
    public static let validadeDoBilhete: TimeInterval = 120
    static let ociosoMax: TimeInterval = 30
    public static let maxNomeDeArquivo = 120

    struct Bilhete {
        let clientId: String
        let de: String
        let nome: String
        let tamanho: Int64
        let validoAte: Date
    }

    private let lock = NSLock()
    private var ligado = false
    private var limiteBytes = UploadReceiverService.limitePadrao
    private var pasta: URL = PastasDoApp.recebidos
    private var bilhetes: [String: Bilhete] = [:]
    private var emAndamento: Set<String> = []   // clientIds com envio em curso
    private var ativos = 0

    /// Avisado (em fila de rede) quando um arquivo terminou de ser gravado.
    public var aoReceber: ((ArquivoRecebido) -> Void)?
    /// Avisado (em fila de rede) a cada avanço de ~2% de um envio, e ao terminar.
    public var aoAndamento: ((EnvioEmAndamento) -> Void)?
    public var agora: () -> Date = Date.init

    public init() {}

    public func configurar(ligado: Bool, limiteBytes: Int64, pasta: URL) {
        lock.lock()
        self.ligado = ligado
        self.limiteBytes = limiteBytes
        self.pasta = pasta
        lock.unlock()
    }

    public var configuracao: (ligado: Bool, limiteBytes: Int64) {
        lock.lock(); defer { lock.unlock() }
        return (ligado, limiteBytes)
    }

    /// Para a próxima sessão: ninguém continua um envio da aula passada.
    public func reset() {
        lock.lock()
        bilhetes.removeAll()
        emAndamento.removeAll()
        ativos = 0
        lock.unlock()
    }

    // MARK: Pedido

    public func pedir(clientId: String, de: String, arquivo: String, tamanho: Int64) -> Result<String, RecusaDeEnvio> {
        lock.lock(); defer { lock.unlock() }
        guard ligado else { return .failure(.desligado) }
        guard tamanho > 0 else { return .failure(.vazio) }
        guard tamanho <= limiteBytes else { return .failure(.grande) }
        guard Self.nomeLimpo(arquivo) != nil else { return .failure(.nomeInvalido) }
        let t = agora()
        bilhetes = bilhetes.filter { $0.value.validoAte > t }
        guard !emAndamento.contains(clientId), !bilhetes.values.contains(where: { $0.clientId == clientId }) else { return .failure(.jaEnviando) }
        guard ativos + bilhetes.count < Self.maxEnviosSimultaneos else { return .failure(.ocupado) }
        let token = UUID().uuidString
        bilhetes[token] = Bilhete(clientId: clientId, de: de, nome: arquivo, tamanho: tamanho, validoAte: t.addingTimeInterval(Self.validadeDoBilhete))
        return .success(token)
    }

    // MARK: Nome e destino

    /// Tira caminho, caracteres de controle e pontos do começo; limita o tamanho mantendo a extensão.
    /// `nil` se não sobrar nome.
    public static func nomeLimpo(_ bruto: String) -> String? {
        let semCaminho = bruto.split(whereSeparator: { $0 == "/" || $0 == "\\" || $0 == ":" }).last.map(String.init) ?? ""
        var nome = String(semCaminho.unicodeScalars.filter { !CharacterSet.controlCharacters.contains($0) })
            .trimmingCharacters(in: .whitespacesAndNewlines)
        while nome.hasPrefix(".") { nome.removeFirst() }
        guard !nome.isEmpty else { return nil }
        if nome.count > maxNomeDeArquivo {
            let ext = (nome as NSString).pathExtension
            let sufixo = ext.isEmpty || ext.count > 12 ? "" : ".\(ext)"
            nome = String(nome.prefix(maxNomeDeArquivo - sufixo.count)) + sufixo
        }
        return nome
    }

    /// Mesmo nome da pasta, com " (2)", " (3)"... antes da extensão se já existir.
    public static func caminhoLivre(em pasta: URL, nome: String) -> URL {
        let fm = FileManager.default
        var url = pasta.appendingPathComponent(nome)
        guard fm.fileExists(atPath: url.path) else { return url }
        let base = (nome as NSString).deletingPathExtension, ext = (nome as NSString).pathExtension
        var n = 2
        repeat {
            url = pasta.appendingPathComponent(ext.isEmpty ? "\(base) (\(n))" : "\(base) (\(n)).\(ext)")
            n += 1
        } while fm.fileExists(atPath: url.path)
        return url
    }

    /// "10 MB" (1 MB = 1.000.000 bytes, como o Finder).
    public static func formatar(_ bytes: Int64) -> String {
        bytes >= 1_000_000 ? "\(bytes / 1_000_000) MB" : "\(bytes / 1000) KB"
    }

    // MARK: Corpo

    /// Atende `POST /upload/<bilhete>`. `inicio` é o que já chegou do corpo junto com o cabeçalho.
    func serve(connection: NWConnection, caminho: String, cabecalhos: String, inicio: Data) {
        let token = String(caminho.dropFirst(Self.rotaDoEnvio.count))
        lock.lock()
        let bilhete = bilhetes.removeValue(forKey: token)
        let valido = bilhete.map { $0.validoAte > agora() } ?? false
        let pastaBase = pasta
        if valido, let b = bilhete { emAndamento.insert(b.clientId); ativos += 1 }
        lock.unlock()
        guard valido, let b = bilhete else { return responder(connection, 403, "{\"ok\":false,\"erro\":\"Envio não autorizado\"}") }
        let declarado = Self.contentLength(cabecalhos)
        guard declarado == b.tamanho else {
            terminar(b)
            return responder(connection, 400, "{\"ok\":false,\"erro\":\"Tamanho diferente do combinado\"}")
        }

        let dia = DateFormatter()
        dia.dateFormat = "yyyy-MM-dd"
        let quem = Self.nomeLimpo(b.de) ?? "Participante"
        let diretorio = pastaBase.appendingPathComponent(dia.string(from: agora()), isDirectory: true).appendingPathComponent(quem, isDirectory: true)
        let fm = FileManager.default
        let temporario = diretorio.appendingPathComponent(".\(token).parte")
        guard (try? fm.createDirectory(at: diretorio, withIntermediateDirectories: true)) != nil,
              fm.createFile(atPath: temporario.path, contents: nil),
              let arquivo = try? FileHandle(forWritingTo: temporario) else {
            terminar(b)
            return responder(connection, 500, "{\"ok\":false,\"erro\":\"Não foi possível gravar o arquivo\"}")
        }

        let recebimento = Recebimento(token: token, connection: connection, bilhete: b, arquivo: arquivo, temporario: temporario, diretorio: diretorio, servico: self)
        recebimento.iniciar(com: inicio)
    }

    func terminar(_ b: Bilhete) {
        lock.lock()
        emAndamento.remove(b.clientId)
        ativos = max(0, ativos - 1)
        lock.unlock()
    }

    static func contentLength(_ req: String) -> Int64? {
        for linha in req.components(separatedBy: "\r\n").dropFirst() {
            let p = linha.split(separator: ":", maxSplits: 1)
            if p.count == 2, p[0].trimmingCharacters(in: .whitespaces).lowercased() == "content-length" {
                return Int64(p[1].trimmingCharacters(in: .whitespaces))
            }
        }
        return nil
    }

    func responder(_ connection: NWConnection, _ status: Int, _ json: String) {
        let texto = [200: "OK", 400: "Bad Request", 403: "Forbidden", 408: "Request Timeout", 413: "Payload Too Large", 500: "Internal Server Error"][status] ?? "Error"
        let corpo = Data(json.utf8)
        let cab = "HTTP/1.1 \(status) \(texto)\r\nContent-Type: application/json; charset=utf-8\r\nContent-Length: \(corpo.count)\r\nCache-Control: no-store\r\nConnection: close\r\n\r\n"
        connection.send(content: Data(cab.utf8) + corpo, completion: .contentProcessed { _ in connection.cancel() })
    }

    /// Estado de um envio em curso. Só as callbacks da própria conexão (fila serial) o tocam.
    private final class Recebimento {
        let token: String
        var ultimoPct = -1
        let connection: NWConnection
        let bilhete: Bilhete
        let arquivo: FileHandle
        let temporario: URL
        let diretorio: URL
        unowned let servico: UploadReceiverService
        var recebidos: Int64 = 0
        var fim = false
        var vigia: DispatchWorkItem?

        init(token: String, connection: NWConnection, bilhete: Bilhete, arquivo: FileHandle, temporario: URL, diretorio: URL, servico: UploadReceiverService) {
            self.token = token; self.connection = connection; self.bilhete = bilhete; self.arquivo = arquivo
            self.temporario = temporario; self.diretorio = diretorio; self.servico = servico
        }

        func avisar(andando: Bool, forcar: Bool = false) {
            let pct = bilhete.tamanho > 0 ? Int(recebidos * 100 / bilhete.tamanho) : 0
            guard forcar || pct >= ultimoPct + 2 else { return }
            ultimoPct = pct
            servico.aoAndamento?(EnvioEmAndamento(id: token, de: bilhete.de, nome: UploadReceiverService.nomeLimpo(bilhete.nome) ?? "arquivo",
                                                  tamanho: bilhete.tamanho, recebidos: recebidos, andando: andando))
        }

        func iniciar(com inicio: Data) {
            avisar(andando: true, forcar: true)
            connection.stateUpdateHandler = { [self] estado in
                switch estado {
                case .failed, .cancelled: abortar(nil)
                default: break
                }
            }
            if !inicio.isEmpty { gravar(inicio) }
            continuar()
        }

        func armarVigia() {
            vigia?.cancel()
            let w = DispatchWorkItem { [self] in abortar((408, "Envio parado")) }
            vigia = w
            DispatchQueue.global().asyncAfter(deadline: .now() + UploadReceiverService.ociosoMax, execute: w)
        }

        func continuar() {
            guard !fim else { return }
            if recebidos >= bilhete.tamanho { return concluir() }
            armarVigia()
            connection.receive(minimumIncompleteLength: 1, maximumLength: 256 * 1024) { [self] dados, _, completo, erro in
                guard !fim else { return }
                if let dados, !dados.isEmpty { gravar(dados) }
                if fim { return }
                if erro != nil || (completo && recebidos < bilhete.tamanho) { return abortar(nil) }
                continuar()
            }
        }

        func gravar(_ dados: Data) {
            guard !fim else { return }
            if recebidos + Int64(dados.count) > bilhete.tamanho { return abortar((413, "Arquivo maior que o combinado")) }
            do { try arquivo.write(contentsOf: dados); recebidos += Int64(dados.count); avisar(andando: true) } catch { abortar((500, "Não foi possível gravar o arquivo")) }
        }

        func concluir() {
            guard !fim else { return }
            fim = true
            vigia?.cancel()
            try? arquivo.close()
            let nome = UploadReceiverService.nomeLimpo(bilhete.nome) ?? "arquivo"
            let destino = UploadReceiverService.caminhoLivre(em: diretorio, nome: nome)
            do {
                try FileManager.default.moveItem(at: temporario, to: destino)
            } catch {
                try? FileManager.default.removeItem(at: temporario)
                servico.terminar(bilhete)
                return servico.responder(connection, 500, "{\"ok\":false,\"erro\":\"Não foi possível gravar o arquivo\"}")
            }
            servico.terminar(bilhete)
            avisar(andando: false, forcar: true)
            servico.aoReceber?(ArquivoRecebido(id: token, nome: destino.lastPathComponent, de: bilhete.de, url: destino, tamanho: bilhete.tamanho))
            servico.responder(connection, 200, "{\"ok\":true}")
        }

        /// Apaga o que foi gravado. Com `resposta`, ainda tenta contar ao navegador; sem, a conexão já caiu.
        func abortar(_ resposta: (Int, String)?) {
            guard !fim else { return }
            fim = true
            vigia?.cancel()
            try? arquivo.close()
            try? FileManager.default.removeItem(at: temporario)
            servico.terminar(bilhete)
            avisar(andando: false, forcar: true)
            if let (status, motivo) = resposta {
                servico.responder(connection, status, "{\"ok\":false,\"erro\":\"\(motivo)\"}")
            } else {
                connection.cancel()
            }
        }
    }
}
