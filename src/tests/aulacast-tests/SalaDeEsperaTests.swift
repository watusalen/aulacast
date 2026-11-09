import Foundation
import AulaCastCore

/// Testes CORE da sala de espera (ADR-010): servidor, Bonjour e mDNS sobem com o app e a
/// transmissão não os liga nem os desliga.
@MainActor
func testesSalaDeEspera(
    _ assertTest: (Bool, String) -> Void,
    _ montarVM: (Bool, Bool) -> (MainViewModel, FakeCaptureService, FakeServer)
) async {
    print("\n--- [40] Sala de espera ---")
    func esperar() async { try? await Task.sleep(nanoseconds: 300_000_000) }

    do {
        let (vm, _, servidor) = montarVM(true, false)
        assertTest(!vm.isRoomOpen && !servidor.isRunning, "Antes de abrir a sala nada está no ar")
        vm.abrirSala()
        vm.abrirSala()
        assertTest(vm.isRoomOpen && servidor.isRunning && servidor.inicios == 1, "A sala abre o servidor uma vez, mesmo chamada duas vezes")
        assertTest((vm.advertiserService as? FakeAdvertiser)?.isAdvertising == true, "A sala liga o Bonjour")
        assertTest(!vm.isStreaming && !vm.isSessionOpen, "Sala aberta não é transmissão")
    }
    do {
        let (vm, captura, servidor) = montarVM(true, false)
        vm.abrirSala()
        vm.startStream()
        await esperar()
        assertTest(vm.isStreaming && captura.isRecording && servidor.inicios == 1, "Transmitir não sobe o servidor de novo")
        assertTest(servidor.controlMessages.last?.type == "STREAM_STARTED", "Ao começar, a sala recebe STREAM_STARTED")

        vm.stopStream()
        await esperar()
        assertTest(!vm.isStreaming && !vm.isSessionOpen && vm.isRoomOpen, "Parar a transmissão mantém a sala aberta")
        assertTest(servidor.isRunning && servidor.paradas == 0 && servidor.transmissoesEncerradas == 1, "Parar não derruba o servidor, só encerra a transmissão")
        assertTest(servidor.controlMessages.contains { $0.type == "STREAM_ENDED" }, "Ao parar, os participantes recebem STREAM_ENDED")

        vm.startStream()
        await esperar()
        assertTest(vm.isStreaming && servidor.inicios == 1, "Nova transmissão reaproveita a sala")
        vm.stopStream()
        await esperar()
    }
    do {
        let (vm, _, servidor) = montarVM(true, false)
        servidor.falhaAoIniciar = true
        vm.abrirSala()
        assertTest(!vm.isRoomOpen && vm.streamErrorMessage?.contains("porta") == true, "Porta ocupada: recado amigável e sem sala")
        vm.startStream()
        await esperar()
        assertTest(!vm.isStreaming && vm.streamErrorMessage != nil, "Sem servidor a transmissão não começa")
        servidor.falhaAoIniciar = false
        vm.startStream()
        await esperar()
        assertTest(vm.isRoomOpen && vm.isStreaming, "Iniciar a transmissão tenta abrir a sala de novo")
        servidor.simularFalha("queda")
        await esperar()
        assertTest(!vm.isRoomOpen && !vm.isStreaming && vm.streamErrorMessage == "queda", "Servidor que cai fecha a sala e a transmissão")
    }
    do {
        let (vm, _, servidor) = montarVM(true, false)
        vm.abrirSala()
        servidor.simularFalha("queda na espera")
        await esperar()
        assertTest(!vm.isRoomOpen && vm.streamErrorMessage == "queda na espera", "Falha na sala de espera mostra o recado")
    }
    do {
        // Quem entrou na sala de espera sobrevive ao início e conta só a partir dele.
        let (vm, _, _) = montarVM(true, false)
        vm.abrirSala()
        vm.didClientConnect(ConnectedClient(id: "c1", name: "Conexão", ipAddress: "10.0.0.7"))
        vm.didIdentifyStudent(clientId: "c1", name: "Ana")
        await esperar()
        assertTest(vm.clientManager.identifiedClients.count == 1, "Quem entra na sala de espera aparece na lista")
        assertTest(vm.ledger.todos().first?.nome == "Ana" && (vm.ledger.todos().first?.naAula ?? 1) == 0, "Na espera o tempo não corre")
        vm.startStream()
        await esperar()
        assertTest(vm.clientManager.totalIdentificadosNaAula == 1, "Quem esperava continua contando em 'X de Y baixaram'")
        assertTest(vm.ledger.todos().count == 1 && vm.ledger.todos().first?.nome == "Ana", "O ledger mantém quem esperava ao começar")
        vm.stopStream()
        await esperar()
    }
    do {
        // Ninguém transmitiu: parar não gera lista de presença.
        let (vm, _, _) = montarVM(true, false)
        vm.pastaDasChamadas = FileManager.default.temporaryDirectory.appendingPathComponent("sala-\(UUID().uuidString)")
        vm.abrirSala()
        vm.didClientConnect(ConnectedClient(id: "c1", name: "Conexão", ipAddress: "10.0.0.7"))
        vm.didIdentifyStudent(clientId: "c1", name: "Ana")
        await esperar()
        vm.stopStream()
        await esperar()
        assertTest(vm.avisoDaChamada == nil, "Sem transmissão não há lista de presença")
    }
    do {
        let h = WebSocketHandlerService()
        assertTest(h.payloadDeBoasVindas()["stream"] as? String == "idle", "Quem entra antes de transmitir recebe stream idle")
        h.broadcastControlMessage(type: "STREAM_STARTED", payload: nil)
        assertTest(h.payloadDeBoasVindas()["stream"] as? String == "live", "Depois de STREAM_STARTED o estado é live")
        h.broadcastControlMessage(type: "STREAM_ENDED", payload: ["reason": ""])
        assertTest(h.payloadDeBoasVindas()["stream"] as? String == "ended", "Depois de STREAM_ENDED o estado é ended")
        h.reset()
        assertTest(h.payloadDeBoasVindas()["stream"] as? String == "idle", "Servidor religado volta a idle")
    }
    do {
        // Duas transmissões seguidas com um participante que não sai: o CSV da 2ª conta a partir do início dela.
        let t0 = Date(timeIntervalSince1970: Double(1_772_460_000 - 1_772_460_000 % 3600)) // hora cheia (UTC)
        let utc = TimeZone(identifier: "UTC")!
        func entrou(_ r: AttendanceSummary) -> String {
            let linha = String(decoding: ChamadaCSV.gerar(resumos: [r], fimDaSessao: t0.addingTimeInterval(7200), fuso: utc), as: UTF8.self)
                .split(separator: "\r\n")[1].split(separator: ";", omittingEmptySubsequences: false)
            return String(linha[2])
        }
        let ledger = AttendanceLedger(clock: { t0 })
        ledger.connected(clientId: "c1", ip: "10.0.0.7", at: t0)
        ledger.identified(clientId: "c1", name: "Ana", at: t0)
        ledger.reset(at: t0.addingTimeInterval(300))
        ledger.setAccruing(true, at: t0.addingTimeInterval(300))
        ledger.setAccruing(false, at: t0.addingTimeInterval(1800))
        let primeira = ledger.todos(agora: t0.addingTimeInterval(1800)).first
        assertTest(primeira.map(entrou)?.hasSuffix(":05") == true, "1ª transmissão: 'Entrou' é o início dela")
        assertTest(Int(primeira?.naAula ?? 0) == 1500, "1ª transmissão: 25 min na aula")

        ledger.reset(at: t0.addingTimeInterval(3900))
        ledger.setAccruing(true, at: t0.addingTimeInterval(3900))
        let segunda = ledger.todos(agora: t0.addingTimeInterval(4500)).first
        assertTest(segunda?.entrouAs == t0.addingTimeInterval(3900) && segunda.map(entrou)?.hasSuffix(":05") == true,
                   "2ª transmissão: 'Entrou' é o início da 2ª, não o da 1ª nem o da conexão")
        assertTest(Int(segunda?.naAula ?? 0) == 600, "2ª transmissão: o tempo conta só desde o início dela (10 min)")
        assertTest(segunda?.conexoes.first?.entrouAs == t0 && segunda?.conectada == true, "O perfil mantém a hora real da conexão")
        assertTest(segunda.map(entrou) != primeira.map(entrou), "As duas listas mostram horas de entrada diferentes")
        // Quem chega no meio da 2ª aula entra no horário real (reset não adianta quem ainda não existe).
        ledger.connected(clientId: "c2", ip: "10.0.0.8", at: t0.addingTimeInterval(4200))
        ledger.identified(clientId: "c2", name: "Bia", at: t0.addingTimeInterval(4200))
        let bia = ledger.todos(agora: t0.addingTimeInterval(4500)).first { $0.nome == "Bia" }
        assertTest(bia?.entrouAs == t0.addingTimeInterval(4200), "Quem chega depois do início entra no horário real")
    }
    do {
        // Duas transmissões seguidas pela view model, com gente conectada.
        let (vm, _, servidor) = montarVM(true, false)
        vm.pastaDasChamadas = FileManager.default.temporaryDirectory.appendingPathComponent("sala2-\(UUID().uuidString)")
        vm.abrirSala()
        for (id, ip, nome) in [("c1", "10.0.0.7", "Ana"), ("c2", "10.0.0.8", "Bia")] {
            vm.didClientConnect(ConnectedClient(id: id, name: "Conexão", ipAddress: ip))
            vm.didIdentifyStudent(clientId: id, name: nome)
        }
        await esperar()
        var tempoNaReabertura: [Double?] = []
        servidor.aoReabrirMetricas = { tempoNaReabertura.append(vm.ledger.todos().first { $0.nome == "Ana" }?.naAula) }
        vm.startStream()
        await esperar()
        assertTest(vm.clientManager.totalIdentificadosNaAula == 2, "1ª transmissão: 'x de y baixaram' conta os dois")
        vm.stopStream()
        await esperar()
        let tempoDaPrimeira = vm.ledger.todos().first { $0.nome == "Ana" }?.naAula ?? 0
        assertTest(tempoDaPrimeira > 0.1, "A 1ª transmissão acumulou tempo (\(tempoDaPrimeira) s)")

        vm.didClientDisconnect(clientId: "c2")
        await esperar()
        let antes = Date()
        vm.startStream()
        await esperar()
        assertTest(vm.clientManager.totalIdentificadosNaAula == 1, "2ª transmissão: o denominador cai para quem ficou (Bia saiu)")
        let ana = vm.ledger.todos().first { $0.nome == "Ana" }
        assertTest((ana?.entrouAs ?? .distantPast) >= antes, "2ª transmissão: Ana 'entra' no início dela")
        assertTest((ana?.conexoes.first?.entrouAs ?? .distantFuture) < antes, "O registro de conexão de Ana guarda a hora real")
        assertTest((ana?.naAula ?? 99) < tempoDaPrimeira + 1 && (ana?.naAula ?? 99) < 0.9, "2ª transmissão: tempo recomeça do zero (\(ana?.naAula ?? -1) s)")
        assertTest(tempoNaReabertura.count == 2 && tempoNaReabertura[1] == 0,
                   "O ledger é zerado ANTES de fechar o arquivo da espera (tempo na 2ª reabertura: \(String(describing: tempoNaReabertura.last ?? nil)))")
        vm.stopStream()
        await esperar()
        let csvs = (try? FileManager.default.contentsOfDirectory(at: vm.pastaDasChamadas, includingPropertiesForKeys: nil))?.filter { $0.pathExtension == "csv" } ?? []
        assertTest(csvs.count == 2, "Cada transmissão gerou a sua lista (\(csvs.count))")
    }
    do {
        // Sala que não abre: tenta de novo sozinha, com recado honesto, e para ao abrir.
        let (vm, _, servidor) = montarVM(true, false)
        vm.esperasParaReabrirSala = [0.05, 0.05]
        servidor.falhaAoIniciar = true
        vm.abrirSala()
        assertTest(!vm.isRoomOpen && vm.streamErrorMessage?.contains("tenta de novo sozinho") == true && vm.streamErrorMessage?.hasSuffix(".") == false,
                   "Porta ocupada: o recado promete nova tentativa, sem ponto final")
        await esperar()
        assertTest(!vm.isRoomOpen, "Enquanto a porta segue ocupada a sala segue fechada")
        servidor.falhaAoIniciar = false
        await esperar()
        assertTest(vm.isRoomOpen && servidor.isRunning && vm.streamErrorMessage == nil, "Liberada a porta, a sala abre sozinha e o recado some")
        let inicios = servidor.inicios
        await esperar()
        assertTest(servidor.inicios == inicios, "Aberta a sala, as tentativas param")
    }
    do {
        // Servidor cai na espera: a sala volta sozinha. Fechar de propósito cancela as tentativas.
        let (vm, _, servidor) = montarVM(true, false)
        vm.esperasParaReabrirSala = [0.05]
        vm.abrirSala()
        vm.esperasParaReabrirSala = [0.15]
        servidor.simularFalha("queda")
        try? await Task.sleep(nanoseconds: 50_000_000)
        assertTest(!vm.isRoomOpen && vm.streamErrorMessage == "queda", "Queda: sala fechada com o recado")
        await esperar()
        assertTest(vm.isRoomOpen && servidor.inicios == 2 && vm.streamErrorMessage == nil, "Queda na espera: a sala reabre sozinha")
        servidor.falhaAoIniciar = true
        servidor.simularFalha("queda 2")
        try? await Task.sleep(nanoseconds: 50_000_000)
        vm.fecharSala()
        servidor.falhaAoIniciar = false
        await esperar()
        assertTest(!vm.isRoomOpen, "Fechar a sala de propósito cancela a reabertura automática")
    }
    do {
        // Servidor cai durante a transmissão: nenhum STREAM_ENDED é transmitido a um servidor parado.
        let (vm, _, servidor) = montarVM(true, false)
        vm.esperasParaReabrirSala = [60]
        vm.abrirSala()
        vm.startStream()
        await esperar()
        servidor.simularFalha("queda")
        await esperar()
        assertTest(!vm.isRoomOpen && !vm.isStreaming && !vm.isSessionOpen, "Queda na transmissão encerra tudo")
        assertTest(!servidor.controlMessages.contains { $0.type == "STREAM_ENDED" }, "Sem sala, não há STREAM_ENDED (o estado 'ended' não vaza para a próxima sala)")
    }
    do {
        // fps do encoder: o cálculo puro. A sessão do VideoToolbox só se verifica num Mac real.
        let a = H264FrameEncoder.parametrosDeTaxa(largura: 1920, altura: 1080, fps: 15)
        let b = H264FrameEncoder.parametrosDeTaxa(largura: 1920, altura: 1080, fps: 30)
        assertTest(a.taxaMediaBps == 1_244_160 && b.taxaMediaBps == 2_488_320, "Taxa alvo 1080p: 15 fps = 1,24 Mbps, 30 fps = 2,49 Mbps (\(a.taxaMediaBps), \(b.taxaMediaBps))")
        assertTest(a.tetoEmBytes == Int(Double(a.taxaMediaBps) * 1.5 / 8) && a.intervaloChaveQuadros == 30 && b.intervaloChaveQuadros == 60,
                   "Teto de picos 1,5x a média e quadro-chave a cada 2 s")
        assertTest(H264FrameEncoder.parametrosDeTaxa(largura: 640, altura: 360, fps: 0).intervaloChaveQuadros == 2
                   && H264FrameEncoder.parametrosDeTaxa(largura: 640, altura: 360, fps: 0).taxaMediaBps == 1_200_000,
                   "fps 0 vira 1 e a taxa respeita o piso")
        let enc = H264FrameEncoder()
        assertTest(enc.aplicado == nil && enc.framesPerSecond == 30, "Sem sessão não há 'aplicado'")
        enc.framesPerSecond = 15
        assertTest(enc.framesPerSecond == 15 && enc.aplicado == nil, "Mudar o fps sem sessão só guarda o pedido para a próxima sessão")
        let (vm, captura, _) = montarVM(true, false)
        assertTest(vm.captureService.frameRate == captura.frameRate, "A view model usa a captura do teste")
    }
    do {
        // `encerrarTransmissao` real, sem soquete (servidor nunca iniciado): não quebra e deixa tudo limpo.
        // NÃO coberto aqui: que os WebSockets seguem conectados (exige o servidor real, modo --tudo).
        let servidor = NetworkListenerService(port: 8399, webAssetsPath: FileManager.default.temporaryDirectory)
        servidor.encerrarTransmissao()
        servidor.encerrarTransmissao()
        assertTest(!servidor.isRunning && servidor.streamSnapshot().quadrosPublicados == 0 && servidor.caminhoDoArquivoDeMetricas == nil,
                   "encerrarTransmissao com o servidor parado é inofensivo e não cria arquivo de métricas")
    }
}
