import SwiftUI

/// Enquetes do anfitrião (ADR-011): o formulário para abrir uma, o andamento ao vivo (barras, quem
/// votou) e o resultado da última encerrada. O desenho segue o protótipo `AulaCast-fluxo-enquete.html`.
public struct EnquetePanelView: View {
    @ObservedObject var viewModel: MainViewModel
    @ObservedObject var enquetes: EnqueteManagerService

    /// O rascunho mora no ViewModel (trocar de aba não o perde); aqui só o que é da tela.
    @State private var erro: String?
    /// Com uma enquete aberta, o formulário só aparece depois de "Nova enquete".
    @State private var mostrandoNova = false

    public init(viewModel: MainViewModel) {
        self.viewModel = viewModel
        self.enquetes = viewModel.enquetes
    }

    public var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 12) {
                if let recado = viewModel.recadoDaEnquete { dica(recado) }
                if let e = enquetes.atual {
                    if e.aberta {
                        aberta(e)
                    } else {
                        encerrada(e)
                        formulario(titulo: "Nova enquete")
                    }
                } else {
                    formulario(titulo: "Criar enquete")
                }
            }
            .padding(.horizontal, 16)
            .padding(.bottom, 16)
            .animation(M3.Mola.padrao, value: enquetes.atual)
        }
    }

    // MARK: - Aberta

    private func aberta(_ e: Enquete) -> some View {
        VStack(alignment: .leading, spacing: 12) {
            cartaoDaPergunta(e, legenda: nil)
            barras(e)
            Text("\(votaram(e)) de \(totalDeParticipantes(e)) participantes votaram")
                .m3(.labelLarge)
                .foregroundColor(M3.onSurfaceVariant)
            if e.anonima {
                dica("Votos anônimos: você não vê quem votou em quê")
            } else {
                listaNominal(e)
            }
            M3Botao(titulo: "Encerrar enquete", variante: .perigo) { viewModel.encerrarEnquete() }
            if mostrandoNova {
                dica("Abrir esta encerra a atual")
                formulario(titulo: "Nova enquete")
            } else {
                M3Botao(titulo: "Nova enquete", icone: "add", variante: .texto) { mostrandoNova = true }
            }
        }
    }

    private func votaram(_ e: Enquete) -> Int { e.votantes }

    /// Quem está na aula agora; nunca menos que quem já votou (alguém pode ter saído).
    private func totalDeParticipantes(_ e: Enquete) -> Int { max(viewModel.linhasDosAlunos.count, e.votantes) }

    /// Uma linha por participante com o que escolheu ou "não votou"; quem votou e já saiu vem depois.
    private func listaNominal(_ e: Enquete) -> some View {
        let linhas = viewModel.linhasDosAlunos
        let presentes = Set(linhas.map(\.pessoaId))
        let saiu = e.votos.keys.filter { !presentes.contains($0) }.sorted { (e.nomes[$0] ?? "") < (e.nomes[$1] ?? "") }
        let itens: [(id: String, nome: String)] = linhas.map { ($0.pessoaId, $0.nome) } + saiu.map { ($0, e.nomes[$0] ?? "") }
        return VStack(spacing: 0) {
            ForEach(itens, id: \.id) { item in
                let escolha = e.escolha(de: item.id)
                HStack(spacing: 10) {
                    Text(iniciais(item.nome))
                        .m3(.labelSmall)
                        .foregroundColor(M3.onPrimaryContainer)
                        .frame(width: 28, height: 28)
                        .background(Circle().fill(M3.primaryContainer))
                    Text(item.nome).m3(.bodyMedium).foregroundColor(M3.onSurface).lineLimit(1)
                    Spacer(minLength: 8)
                    Text(escolha.isEmpty ? "não votou" : escolha)
                        .m3(.bodySmall)
                        .foregroundColor(M3.onSurfaceVariant)
                        .lineLimit(1)
                        .truncationMode(.tail)
                }
                .padding(.vertical, 6)
            }
        }
        .padding(.horizontal, 12)
        .padding(.vertical, 6)
        .m3Superficie(M3.surfaceContainer, canto: M3.Canto.grande)
    }

    private func iniciais(_ nome: String) -> String {
        String(nome.split(separator: " ").prefix(2).compactMap(\.first)).uppercased()
    }

    // MARK: - Encerrada

    private func encerrada(_ e: Enquete) -> some View {
        VStack(alignment: .leading, spacing: 12) {
            cartaoDaPergunta(e, legenda: "Última enquete (encerrada)")
            barras(e)
            Text("\(e.votantes) de \(totalDeParticipantes(e)) votaram")
                .m3(.labelLarge)
                .foregroundColor(M3.onSurfaceVariant)
        }
    }

    // MARK: - Peças

    private func cartaoDaPergunta(_ e: Enquete, legenda: String?) -> some View {
        VStack(alignment: .leading, spacing: 8) {
            if let legenda { Text(legenda).m3(.labelMedium).foregroundColor(M3.onSurfaceVariant) }
            Text(e.pergunta).m3(.titleSmall).foregroundColor(M3.onSurface)
                .fixedSize(horizontal: false, vertical: true)
            HStack(spacing: 6) {
                etiqueta(e.tipo, fundo: M3.surfaceContainerHigh)
                etiqueta(e.anonima ? "Votos anônimos" : "Nominal",
                         fundo: e.anonima ? M3.primaryContainer : M3.tertiaryContainer)
            }
        }
        .frame(maxWidth: .infinity, alignment: .leading)
        .padding(12)
        .m3Superficie(M3.surfaceContainer, canto: M3.Canto.grande)
    }

    private func etiqueta(_ texto: String, fundo: Color) -> some View {
        Text(texto)
            .m3(.labelSmall)
            .foregroundColor(M3.onSurface)
            .padding(.horizontal, 8)
            .frame(height: 20)
            .background(Capsule().fill(fundo))
    }

    private func barras(_ e: Enquete) -> some View {
        let totais = e.totais
        return VStack(spacing: 10) {
            ForEach(e.opcoes) { o in
                let n = totais[o.id] ?? 0
                let p = e.percentual(n)
                VStack(alignment: .leading, spacing: 4) {
                    HStack(alignment: .firstTextBaseline, spacing: 8) {
                        Text(o.texto).m3(.bodyMedium).foregroundColor(M3.onSurface)
                            .fixedSize(horizontal: false, vertical: true)
                        Spacer(minLength: 8)
                        Text("\(n) (\(p)%)").m3(.labelLarge).foregroundColor(M3.onSurface)
                    }
                    GeometryReader { g in
                        ZStack(alignment: .leading) {
                            Capsule().fill(M3.surfaceContainerHigh)
                            Capsule().fill(M3.primary).frame(width: g.size.width * CGFloat(p) / 100)
                        }
                    }
                    .frame(height: 10)
                    .animation(M3.Mola.lenta, value: p)
                }
            }
        }
    }

    private func dica(_ texto: String) -> some View {
        HStack(spacing: 0) {
            Rectangle().fill(M3.primary).frame(width: 4)
            Text(texto)
                .m3(.bodySmall)
                .foregroundColor(M3.onSurfaceVariant)
                .padding(.horizontal, 12)
                .padding(.vertical, 8)
                .fixedSize(horizontal: false, vertical: true)
            Spacer(minLength: 0)
        }
        .background(M3.surfaceContainer)
        .clipShape(RoundedRectangle(cornerRadius: M3.Canto.medio, style: .continuous))
    }

    // MARK: - Formulário

    private func formulario(titulo: String) -> some View {
        VStack(alignment: .leading, spacing: 8) {
            Text(titulo).m3(.titleSmall).foregroundColor(M3.onSurface).padding(.top, 4)

            rotulo("Pergunta")
            campo("Ex.: Qual linguagem vamos ver primeiro?", texto: $viewModel.rascunhoDaEnquete.pergunta, linhas: 2...4)
                .onChange(of: viewModel.rascunhoDaEnquete.pergunta) { novo in
                    if novo.count > EnqueteManagerService.maxPergunta {
                        viewModel.rascunhoDaEnquete.pergunta = String(novo.prefix(EnqueteManagerService.maxPergunta))
                    }
                }
            Text("\(viewModel.rascunhoDaEnquete.pergunta.count)/\(EnqueteManagerService.maxPergunta)")
                .m3(.labelSmall)
                .foregroundColor(M3.onSurfaceVariant)
                .frame(maxWidth: .infinity, alignment: .trailing)

            rotulo("Opções (\(EnqueteManagerService.minOpcoes) a \(EnqueteManagerService.maxOpcoes))")
            ForEach($viewModel.rascunhoDaEnquete.campos) { $c in
                HStack(spacing: 4) {
                    campo("Opção \((viewModel.rascunhoDaEnquete.campos.firstIndex { $0.id == c.id } ?? 0) + 1)", texto: $c.texto)
                        .onChange(of: c.texto) { novo in
                            if novo.count > EnqueteManagerService.maxOpcao { c.texto = String(novo.prefix(EnqueteManagerService.maxOpcao)) }
                        }
                    if viewModel.rascunhoDaEnquete.campos.count > EnqueteManagerService.minOpcoes {
                        M3BotaoDeIcone(icone: "close", variante: .padrao, tamanho: 32, ajuda: "Remover a opção") {
                            viewModel.rascunhoDaEnquete.campos.removeAll { $0.id == c.id }
                        }
                    }
                }
            }
            if viewModel.rascunhoDaEnquete.campos.count < EnqueteManagerService.maxOpcoes {
                M3Botao(titulo: "Adicionar opção", icone: "add", variante: .texto, altura: 36) { viewModel.rascunhoDaEnquete.campos.append(.init()) }
            }

            M3LinhaDeAlternancia(titulo: "Múltipla escolha", ligado: $viewModel.rascunhoDaEnquete.multipla).padding(.horizontal, -8)
            M3LinhaDeAlternancia(titulo: "Votos anônimos", ligado: $viewModel.rascunhoDaEnquete.anonima).padding(.horizontal, -8)

            if let erro { Text(erro).m3(.bodySmall).foregroundColor(M3.error) }
            M3Botao(titulo: "Abrir enquete") { abrir() }.padding(.top, 4)
        }
    }

    private func rotulo(_ texto: String) -> some View {
        Text(texto).m3(.labelMedium).foregroundColor(M3.onSurfaceVariant).padding(.top, 4)
    }

    private func campo(_ dica: String, texto: Binding<String>, linhas: ClosedRange<Int> = 1...1) -> some View {
        TextField(dica, text: texto, axis: .vertical)
            .textFieldStyle(.plain)
            .lineLimit(linhas)
            .m3(.bodyMedium)
            .foregroundColor(M3.onSurface)
            .padding(.horizontal, 12)
            .padding(.vertical, 9)
            .overlay(RoundedRectangle(cornerRadius: M3.Canto.pequeno, style: .continuous).stroke(M3.outline, lineWidth: 1))
    }

    private func abrir() {
        let r = viewModel.rascunhoDaEnquete
        if let falha = viewModel.abrirEnquete(pergunta: r.pergunta, opcoes: r.campos.map(\.texto), multipla: r.multipla, anonima: r.anonima) {
            erro = falha.mensagem
            return
        }
        erro = nil
        mostrandoNova = false
        viewModel.rascunhoDaEnquete = RascunhoDaEnquete()
    }
}
