import Foundation
import AppKit

/// Arquivos que os participantes enviam ao anfitrião (ADR-013): liga a configuração à rede e a lista à tela.
extension MainViewModel {
    /// Manda ao servidor se o recebimento está ligado, o teto por arquivo e a pasta de destino.
    func aplicarRecebimentoNoServidor() {
        serverService.configurarRecebimento(ligado: recebimentoLigado, limiteBytes: limiteDeRecebimento, pasta: pastaDosRecebidos)
    }

    /// Chamado uma vez, no `init`.
    func ligarRecebimento() {
        serverService.onArquivoRecebido = { [weak self] arquivo in
            Task { @MainActor in self?.registrarRecebido(arquivo) }
        }
        serverService.onEnvioEmAndamento = { [weak self] envio in
            Task { @MainActor in self?.registrarAndamento(envio) }
        }
        aplicarRecebimentoNoServidor()
    }

    func registrarAndamento(_ envio: EnvioEmAndamento) {
        if !envio.andando { enviosEmAndamento.removeAll { $0.id == envio.id }; return }
        if let i = enviosEmAndamento.firstIndex(where: { $0.id == envio.id }) { enviosEmAndamento[i] = envio } else { enviosEmAndamento.append(envio) }
    }

    func registrarRecebido(_ arquivo: ArquivoRecebido) {
        arquivosRecebidos.insert(arquivo, at: 0)
    }

    public func abrirRecebido(_ arquivo: ArquivoRecebido) {
        NSWorkspace.shared.open(arquivo.url)
    }

    public func mostrarRecebidoNoFinder(_ arquivo: ArquivoRecebido) {
        NSWorkspace.shared.activateFileViewerSelecting([arquivo.url])
    }

    /// "Salvar em…": copia um arquivo para onde o anfitrião escolher.
    public func salvarRecebido(_ arquivo: ArquivoRecebido) {
        let painel = NSSavePanel()
        painel.nameFieldStringValue = arquivo.nome
        painel.prompt = "Salvar"
        guard painel.runModal() == .OK, let destino = painel.url else { return }
        copiarRecebidos([arquivo], para: destino.deletingLastPathComponent(), nomeFixo: destino.lastPathComponent)
    }

    /// "Salvar todos": copia todos para uma pasta escolhida.
    public func salvarTodosOsRecebidos() {
        let painel = NSOpenPanel()
        painel.canChooseFiles = false
        painel.canChooseDirectories = true
        painel.canCreateDirectories = true
        painel.prompt = "Salvar aqui"
        painel.message = "Escolha a pasta para guardar os arquivos recebidos"
        guard painel.runModal() == .OK, let pasta = painel.url else { return }
        copiarRecebidos(arquivosRecebidos, para: pasta, nomeFixo: nil)
    }

    private func copiarRecebidos(_ lista: [ArquivoRecebido], para pasta: URL, nomeFixo: String?) {
        var falhas = 0
        for a in lista {
            let destino = UploadReceiverService.caminhoLivre(em: pasta, nome: nomeFixo ?? a.nome)
            do { try FileManager.default.copyItem(at: a.url, to: destino) } catch { falhas += 1 }
        }
        recadoDosRecebidos = falhas == 0 ? nil : "Não foi possível salvar \(falhas) \(falhas == 1 ? "arquivo" : "arquivos")"
    }
}
