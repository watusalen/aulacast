import SwiftUI
import AppKit
import UniformTypeIdentifiers

/// Arquivos que o professor disponibiliza para a turma baixar (SRP).
public struct SharedFilesPanelView: View {
    @ObservedObject var viewModel: MainViewModel
    @State private var arrastandoPorCima = false
    @Environment(\.accessibilityReduceMotion) private var reduzirMovimento
    /// Arquivos recém-compartilhados, destacados por alguns segundos para o professor ver
    /// que entraram na lista da turma.
    @State private var recentes: Set<String> = []
    @State private var idsConhecidos: Set<String> = []

    public init(viewModel: MainViewModel) {
        self.viewModel = viewModel
    }

    private enum Aba { case meus, recebidos }
    @State private var aba: Aba = .meus

    public var body: some View {
        VStack(spacing: 0) {
            HStack(spacing: 6) {
                aba("Meus arquivos", .meus, contador: nil)
                aba("Dos participantes", .recebidos, contador: viewModel.arquivosRecebidos.count + viewModel.enviosEmAndamento.count)
                Spacer(minLength: 0)
            }
            .padding(.horizontal, 16)
            .padding(.top, 8)
            .padding(.bottom, 12)
            switch aba {
            case .meus: compartilhados
            case .recebidos: RecebidosPanelView(viewModel: viewModel)
            }
        }
    }

    /// Pílula de aba do desenho: selecionada em azul-tonal (com contador), as outras só com contorno.
    private func aba(_ titulo: String, _ valor: Aba, contador: Int?) -> some View {
        let ativa = aba == valor
        return Button { aba = valor } label: {
            HStack(spacing: 8) {
                Text(titulo).font(M3Tipo.fonte(tamanho: 14, peso: ativa ? 500 : 400)).lineLimit(1).fixedSize()
                if let contador, contador > 0 {
                    Text("\(contador)")
                        .font(M3Tipo.fonte(tamanho: 12, peso: 500))
                        .foregroundColor(M3.secondaryContainer)
                        .frame(minWidth: 20, minHeight: 20)
                        .padding(.horizontal, 3)
                        .background(Capsule().fill(M3.onSecondaryContainer))
                }
            }
            .foregroundColor(ativa ? M3.onSecondaryContainer : M3.onSurface)
            .padding(.horizontal, 14)
            .frame(height: 36)
            .background(Capsule().fill(ativa ? M3.secondaryContainer : Color.clear))
            .overlay(Capsule().stroke(M3.outline, lineWidth: ativa ? 0 : 1.5))
            .contentShape(Capsule())
        }
        .buttonStyle(.plain)
        .accessibilityAddTraits(ativa ? .isSelected : [])
    }

    private var compartilhados: some View {
        VStack(alignment: .leading, spacing: 12) {
            // Sem arquivos, a área de soltar é a única coisa do painel e ocupa todo ele;
            // com arquivos, vira um cartão compacto no topo e a lista segue abaixo.
            areaDeSoltar(preenche: viewModel.sharedFiles.isEmpty)
                .padding(.horizontal, 16)
                .padding(.bottom, viewModel.sharedFiles.isEmpty ? 16 : 0)

            if let aviso = viewModel.sharedFilesNotice {
                HStack(alignment: .center, spacing: 8) {
                    M3Icone(nome: "warning", tamanho: 18, preenchido: true)
                    Text(aviso).m3(.bodySmall).fixedSize(horizontal: false, vertical: true)
                }
                .foregroundColor(M3.onErrorContainer)
                .padding(12)
                .m3Superficie(M3.errorContainer, canto: M3.Canto.medio)
                .padding(.horizontal, 16)
            }

            if !viewModel.sharedFiles.isEmpty {
                ScrollView {
                    VStack(spacing: 4) {
                        ForEach(viewModel.sharedFiles) { arquivo in
                            linha(arquivo)
                                .transition(.move(edge: .top).combined(with: .opacity))
                        }
                    }
                    .padding(.horizontal, 8)
                    .padding(.bottom, 12)
                    .animation(M3.Mola.padrao, value: viewModel.sharedFiles)
                    .animation(M3.Mola.lenta, value: recentes)
                }
            }
        }
        .padding(.top, 4)
        .onDrop(of: [UTType.fileURL], isTargeted: $arrastandoPorCima) { itens in
            receberArrastados(itens)
            return true
        }
        .onAppear { idsConhecidos = Set(viewModel.sharedFiles.map(\.id)) }
        .onChange(of: viewModel.sharedFiles) { arquivos in
            let ids = Set(arquivos.map(\.id))
            let novos = ids.subtracting(idsConhecidos)
            idsConhecidos = ids
            guard !novos.isEmpty else { return }
            recentes.formUnion(novos)
            DispatchQueue.main.asyncAfter(deadline: .now() + 2.5) {
                recentes.subtract(novos)
            }
        }
    }

    /// Área de arrastar e soltar sempre no topo da aba: cartão de borda tracejada com o botão
    /// "Escolher arquivos" dentro. Ao arrastar algo por cima, vira primaryContainer com borda
    /// sólida em primary. A soltura em si é tratada pelo `onDrop` do painel inteiro.
    private func areaDeSoltar(preenche: Bool) -> some View {
        let forma = RoundedRectangle(cornerRadius: M3.Canto.extraGrande, style: .continuous)
        return VStack(spacing: 12) {
            M3Icone(nome: arrastandoPorCima ? "download" : "upload", tamanho: 40, preenchido: arrastandoPorCima)
                .foregroundColor(arrastandoPorCima ? M3.primary : M3.onSurfaceVariant)
            Text(arrastandoPorCima ? "Solte para compartilhar" : "Arraste arquivos até aqui")
                .m3(.titleMedium)
                .foregroundColor(arrastandoPorCima ? M3.onPrimaryContainer : M3.onSurface)
                .multilineTextAlignment(.center)
            M3Botao(titulo: "Escolher arquivos", variante: .tonal, altura: 40) {
                escolherArquivos()
            }
            .padding(.top, 4)
            .help("Escolher arquivos para os participantes baixarem")
        }
        .frame(maxWidth: .infinity, maxHeight: preenche ? .infinity : nil)
        .padding(.vertical, 20)
        .padding(.horizontal, 16)
        .background(forma.fill(arrastandoPorCima ? M3.primaryContainer : Color.clear))
        .overlay(
            forma.strokeBorder(
                arrastandoPorCima ? M3.primary : M3.outline,
                style: arrastandoPorCima ? StrokeStyle(lineWidth: 2)
                                         : StrokeStyle(lineWidth: 1.5, dash: [6, 4])
            )
        )
        .animation(reduzirMovimento ? nil : M3.Mola.rapida, value: arrastandoPorCima)
        .accessibilityElement(children: .contain)
        .accessibilityLabel("Área para soltar arquivos")
    }

    /// Item de lista do Material: ícone à esquerda, nome, e uma informação por linha
    /// (o painel tem 360 pt; lado a lado o nome e o estado saíam cortados).
    private func linha(_ arquivo: SharedFile) -> some View {
        HStack(alignment: .top, spacing: 14) {
            ZStack {
                RoundedRectangle(cornerRadius: M3.Canto.medio, style: .continuous)
                    .fill(M3.secondaryContainer)
                M3Icone(nome: "description", tamanho: 22)
                    .foregroundColor(M3.onSecondaryContainer)
            }
            .frame(width: 40, height: 40)

            VStack(alignment: .leading, spacing: 2) {
                Text(arquivo.name)
                    .m3(.bodyLarge)
                    .foregroundColor(M3.onSurface)
                    .lineLimit(1)
                    .truncationMode(.middle)
                    .help(arquivo.name)
                Text(ByteCountFormatter.string(fromByteCount: arquivo.size, countStyle: .file))
                    .m3(.bodyMedium)
                    .foregroundColor(M3.onSurfaceVariant)
                situacao(viewModel.fileDownloadStats[arquivo.id])
            }
            Spacer(minLength: 0)
            M3BotaoDeIcone(icone: "close", variante: .padrao, tamanho: 36, ajuda: "Parar de compartilhar") {
                viewModel.removeSharedFile(id: arquivo.id)
            }
        }
        .padding(.horizontal, 12)
        .padding(.vertical, 10)
        .background(
            RoundedRectangle(cornerRadius: M3.Canto.grande, style: .continuous)
                .fill(recentes.contains(arquivo.id) ? M3.tertiaryContainer : Color.clear)
        )
    }

    /// O estado do arquivo numa frase curta, que cabe no painel de 360 pt:
    /// ninguém baixou ainda → para quantos está disponível; já baixaram → "3 de 4
    /// baixaram". Downloads em andamento não aparecem: o que interessa ao professor é
    /// quem já tem o arquivo.
    ///
    /// `alunos` é o histórico permanente da aula (`totalIdentificadosNaAula`), não quem
    /// está conectado agora: um aluno que baixa e sai não pode fazer o "de Y" encolher e
    /// esconder que ele passou por ali — antes, com a contagem ao vivo, "3 de 3 baixaram"
    /// virava "2 de 2" assim que alguém saía.
    private func situacao(_ estatisticas: FileDownloadStats?) -> some View {
        let alunos = viewModel.clientManager.totalIdentificadosNaAula
        let concluidos = estatisticas?.concluidos ?? 0
        let frase: String
        if concluidos > 0 {
            // `max` é defensivo: em tese um download pode vir de um IP que nunca passou
            // pelo IDENTIFY (a contagem de concluídos é por IP na conexão HTTP, à parte
            // da lista de alunos identificados) — sem ele, "5 de 3 baixaram" seria possível.
            let total = max(alunos, concluidos)
            frase = alunos > 0 ? "\(concluidos) de \(total) baixaram"
                               : (concluidos == 1 ? "1 baixou" : "\(concluidos) baixaram")
        } else {
            switch alunos {
            case 0: frase = "Disponível para os participantes"
            case 1: frase = "Disponível para 1 participante"
            default: frase = "Disponível para \(alunos) participantes"
            }
        }
        // Só o texto: sem ícone ao lado do "x de y baixaram".
        return Text(frase)
            .foregroundColor(M3.onSurfaceVariant)
        .m3(.labelMedium)
        .lineLimit(1)
        .padding(.top, 2)
    }

    private func escolherArquivos() {
        let painel = NSOpenPanel()
        painel.canChooseFiles = true
        painel.canChooseDirectories = false
        painel.allowsMultipleSelection = true
        painel.prompt = "Compartilhar"
        painel.message = "Escolha os arquivos que os participantes vão poder baixar"
        guard painel.runModal() == .OK else { return }
        viewModel.shareFiles(painel.urls)
    }

    private func receberArrastados(_ itens: [NSItemProvider]) {
        // Junta todos os arquivos soltos e compartilha de uma vez: assim o aviso de arquivos
        // pulados vale para o lote inteiro, não só para o último item.
        let grupo = DispatchGroup()
        let fila = DispatchQueue(label: "aulacast.arrastados")
        var urls: [URL] = []
        for item in itens {
            grupo.enter()
            _ = item.loadObject(ofClass: URL.self) { url, _ in
                if let url { fila.sync { urls.append(url) } }
                grupo.leave()
            }
        }
        grupo.notify(queue: .main) {
            let recebidos = fila.sync { urls }
            guard !recebidos.isEmpty else { return }
            viewModel.shareFiles(recebidos)
        }
    }
}
