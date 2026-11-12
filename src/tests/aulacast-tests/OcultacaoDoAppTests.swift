import Foundation
import AulaCastCore

/// Testes CORE da opção "Mostrar o AulaCast na transmissão": por padrão o app fica oculto da
/// captura e o usuário pode liberá-lo. Não chama o setter, que atualiza a lista de fontes pelo
/// ScreenCaptureKit (e pode abrir o pedido de permissão na máquina de quem roda os testes).
@MainActor
func testesOcultacaoDoApp(_ assertTest: (Bool, String) -> Void) async {
    print("\n--- [41] Mostrar o AulaCast na transmissão ---")

    // Decisão pura de quem sai da captura do monitor.
    let eu: Int32 = 100
    func excluir(_ pid: Int32, _ bundle: String?, mostrar: Bool, escondidos: Set<String> = []) -> Bool {
        ScreenCaptureService.deveExcluirDaCaptura(
            processID: pid, bundleID: bundle, processoAtual: eu, mostrarOAulaCast: mostrar, escondidos: escondidos)
    }
    assertTest(excluir(eu, "com.aulacast", mostrar: false), "Oculto (padrão): o próprio AulaCast sai da captura")
    assertTest(excluir(eu, nil, mostrar: false), "Oculto: sai mesmo sem bundle (rodando por swift run)")
    assertTest(!excluir(eu, "com.aulacast", mostrar: true), "Liberado: o AulaCast aparece como um app normal")
    assertTest(!excluir(eu, nil, mostrar: true), "Liberado: aparece também sem bundle")
    assertTest(excluir(200, "com.apple.MobileSMS", mostrar: true, escondidos: ["com.apple.MobileSMS"]),
               "Liberar o AulaCast não desfaz os apps ocultos pelo usuário")
    assertTest(!excluir(200, "com.apple.Safari", mostrar: false, escondidos: ["com.apple.MobileSMS"]),
               "Outro app não escondido continua aparecendo")
    assertTest(!excluir(200, nil, mostrar: false, escondidos: [""]), "Sem bundle e processo de outro app: não exclui")
    assertTest(!excluir(200, "", mostrar: false, escondidos: [""]), "Bundle vazio nunca conta como oculto")

    // Preferência persistida (a leitura é do UserDefaults injetado, não do do usuário).
    let nome = "aulacast.teste.ocultacao.\(UUID().uuidString)"
    guard let prefs = UserDefaults(suiteName: nome) else {
        assertTest(false, "Não consegui criar o UserDefaults de teste")
        return
    }
    defer { prefs.removePersistentDomain(forName: nome) }
    let store = HiddenAppsStore(defaults: prefs)

    let padrao = ScreenCaptureService(store: store, preferencias: prefs)
    assertTest(padrao.mostrarOAulaCast == false, "Padrão: o AulaCast vem oculto da transmissão")

    prefs.set(true, forKey: ScreenCaptureService.chaveMostrarOAulaCast)
    let liberado = ScreenCaptureService(store: store, preferencias: prefs)
    assertTest(liberado.mostrarOAulaCast == true, "A escolha de mostrar o AulaCast é lembrada na próxima abertura")

    prefs.set(false, forKey: ScreenCaptureService.chaveMostrarOAulaCast)
    let denovo = ScreenCaptureService(store: store, preferencias: prefs)
    assertTest(denovo.mostrarOAulaCast == false, "Voltar a ocultar também é lembrado")
}
