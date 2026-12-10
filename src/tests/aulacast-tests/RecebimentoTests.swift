import Foundation
import AulaCastCore

/// Testes CORE do recebimento de arquivos dos participantes (ADR-013): nome, limites e bilhetes. Sem rede.
@MainActor
func testesRecebimento(_ assertTest: (Bool, String) -> Void) async {
    print("\n--- [48] Recebimento de arquivos ---")
    typealias S = UploadReceiverService
    assertTest(S.nomeLimpo("../../etc/passwd") == "passwd", "Nome: caminho é descartado")
    assertTest(S.nomeLimpo("C:\\Users\\ana\\trabalho.pdf") == "trabalho.pdf", "Nome: caminho do Windows é descartado")
    assertTest(S.nomeLimpo(".bashrc") == "bashrc", "Nome: pontos do começo saem (nada de arquivo oculto)")
    assertTest(S.nomeLimpo("   ") == nil && S.nomeLimpo("///") == nil, "Nome: vazio ou só separador é recusado")
    assertTest(S.nomeLimpo("a\u{0}b\nc.txt") == "abc.txt", "Nome: caracteres de controle saem")
    let longo = String(repeating: "x", count: 300) + ".pdf"
    let cortado = S.nomeLimpo(longo) ?? ""
    assertTest(cortado.count == S.maxNomeDeArquivo && cortado.hasSuffix(".pdf"), "Nome: o tamanho é limitado e a extensão fica")

    let pasta = FileManager.default.temporaryDirectory.appendingPathComponent("aulacast-recebidos-\(UUID().uuidString)")
    try? FileManager.default.createDirectory(at: pasta, withIntermediateDirectories: true)
    defer { try? FileManager.default.removeItem(at: pasta) }
    FileManager.default.createFile(atPath: pasta.appendingPathComponent("a.pdf").path, contents: Data())
    FileManager.default.createFile(atPath: pasta.appendingPathComponent("a (2).pdf").path, contents: Data())
    assertTest(S.caminhoLivre(em: pasta, nome: "a.pdf").lastPathComponent == "a (3).pdf", "Destino: nome repetido ganha (3), sem sobrescrever")
    assertTest(S.caminhoLivre(em: pasta, nome: "b.pdf").lastPathComponent == "b.pdf", "Destino: nome livre fica como veio")

    let s = UploadReceiverService()
    s.configurar(ligado: false, limiteBytes: S.limitePadrao, pasta: pasta)
    assertTest(s.pedir(clientId: "c1", de: "Ana", arquivo: "a.pdf", tamanho: 100) == .failure(.desligado), "Pedido: desligado recusa")
    s.configurar(ligado: true, limiteBytes: S.limitePadrao, pasta: pasta)
    assertTest(s.pedir(clientId: "c1", de: "Ana", arquivo: "a.pdf", tamanho: 0) == .failure(.vazio), "Pedido: arquivo vazio recusa")
    assertTest(s.pedir(clientId: "c1", de: "Ana", arquivo: "a.pdf", tamanho: 10_000_001) == .failure(.grande), "Pedido: acima de 10 MB recusa")
    assertTest(s.pedir(clientId: "c1", de: "Ana", arquivo: "///", tamanho: 10) == .failure(.nomeInvalido), "Pedido: nome inválido recusa")
    if case .success(let bilhete) = s.pedir(clientId: "c1", de: "Ana", arquivo: "a.pdf", tamanho: 10_000_000) {
        assertTest(!bilhete.isEmpty, "Pedido: exatamente 10 MB passa e devolve bilhete")
    } else { assertTest(false, "Pedido: exatamente 10 MB passa e devolve bilhete") }
    assertTest(s.pedir(clientId: "c1", de: "Ana", arquivo: "b.pdf", tamanho: 10) == .failure(.jaEnviando), "Pedido: um envio por vez por pessoa")
    for i in 2...4 { _ = s.pedir(clientId: "c\(i)", de: "P\(i)", arquivo: "x.pdf", tamanho: 10) }
    assertTest(s.pedir(clientId: "c9", de: "Zé", arquivo: "x.pdf", tamanho: 10) == .failure(.ocupado), "Pedido: no máximo \(S.maxEnviosSimultaneos) envios ao mesmo tempo")

    s.configurar(ligado: true, limiteBytes: 50_000_000, pasta: pasta)
    s.reset()
    if case .success = s.pedir(clientId: "c1", de: "Ana", arquivo: "g.zip", tamanho: 50_000_000) {
        assertTest(true, "Limite: o anfitrião pode subir para 50 MB")
    } else { assertTest(false, "Limite: o anfitrião pode subir para 50 MB") }
    assertTest(S.limitesPermitidos == [10, 25, 50, 100, 200, 500].map { Int64($0) * 1_000_000 }, "Limite: opções 10/25/50/100/200/500 MB")

    // Bilhete vencido
    let v = UploadReceiverService()
    var relogio = Date()
    v.agora = { relogio }
    v.configurar(ligado: true, limiteBytes: S.limitePadrao, pasta: pasta)
    _ = v.pedir(clientId: "c1", de: "Ana", arquivo: "a.pdf", tamanho: 10)
    relogio = relogio.addingTimeInterval(S.validadeDoBilhete + 1)
    if case .success = v.pedir(clientId: "c1", de: "Ana", arquivo: "a.pdf", tamanho: 10) {
        assertTest(true, "Bilhete: vencido libera um novo pedido")
    } else { assertTest(false, "Bilhete: vencido libera um novo pedido") }
    assertTest(S.formatar(10_000_000) == "10 MB", "Formato: 10 MB")
}
