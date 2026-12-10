import SwiftUI

/// Enquetes do anfitrião (ADR-011): o formulário para abrir uma, o andamento ao vivo (barras, quem
/// votou) e o resultado da última encerrada. O desenho segue o protótipo `AulaCast-fluxo-enquete.html`.
public struct EnquetePanelView: View {
    @ObservedObject var viewModel: MainViewModel
    @ObservedObject var enquetes: EnqueteManagerService

    /// O rascunho mora no ViewModel (trocar de aba não o perde); aqui só o que é da tela.
    @State private var erro: ErroDaEnquete?
    /// Id da enquete cujo encerramento espera confirmação.
    @State private var confirmandoEncerrar: String?
    @FocusState private var emFoco: String?
    @Environment(\.accessibilityReduceMotion) private var reduzirMovimento
    @State private var tela: Tela = .inicio
    /// Id da enquete cujo pop-up "quem votou" está aberto.
    @State private var quemVotouId: String?
    /// Enquete cuja lista deve reabrir quando o perfil aberto a partir dela for fechado.
    @State private var voltarParaALista: String?

    /// Três telas: o início (botão e cards das enquetes realizadas), o formulário e o detalhe de uma.
    private enum Tela: Equatable { case inicio, criando, detalhe(String) }

    let voltarAFerramentas: (() -> Void)?
    let fechar: () -> Void

    init(viewModel: MainViewModel, voltarAFerramentas: (() -> Void)? = nil, fechar: @escaping () -> Void) {
        self.voltarAFerramentas = voltarAFerramentas
        self.viewModel = viewModel
        self.enquetes = viewModel.enquetes
        self.fechar = fechar
    }

    /// O título do topo do painel acompanha a tela: "Enquetes" (início), "Nova enquete" ou "Enquete" (detalhe).
    private var titulo: String {
        switch tela {
        case .inicio: return "Enquetes"
        case .criando: return "Nova enquete"
        case .detalhe: return "Enquete"
        }
    }

    /// A seta do topo: de "Não votaram" volta ao detalhe da enquete; das demais, ao início.
    private var voltarDaTela: (() -> Void)? {
        switch tela {
        case .inicio: return voltarAFerramentas
        default: return { erro = nil; tela = .inicio }
        }
    }

    public var body: some View {
        VStack(spacing: 0) {
            CabecalhoDoPainel(titulo: titulo, voltar: voltarDaTela, fechar: fechar)
            if tela == .inicio && enquetes.realizadas.isEmpty {
                // Sem enquetes: o botão no topo e o aviso no centro do painel, como em Participantes e Arquivos.
                VStack(alignment: .leading, spacing: 12) {
                    if let recado = viewModel.recadoDaEnquete { dica(recado) }
                    estadoVazio
                }
                .padding(.horizontal, 16)
                .padding(.bottom, 16)
            } else {
                ScrollView {
                    VStack(alignment: .leading, spacing: 12) {
                        if let recado = viewModel.recadoDaEnquete { dica(recado) }
                        switch tela {
                        case .inicio: inicio
                        case .criando: criar
                        case .detalhe(let id): detalhe(id)
                        }
                    }
                    .padding(.horizontal, 16)
                    .padding(.bottom, 16)
                    .animation(reduzirMovimento ? nil : M3.Mola.padrao, value: tela)
                }
            }
        }
        .sheet(isPresented: Binding(get: { quemVotouId != nil }, set: { if !$0 { quemVotouId = nil } })) {
            if let id = quemVotouId { popupQuemVotou(id) }
        }
        .alert("Encerrar a enquete?", isPresented: Binding(get: { confirmandoEncerrar != nil }, set: { if !$0 { confirmandoEncerrar = nil } })) {
            Button("Cancelar", role: .cancel) {}
            Button("Encerrar", role: .destructive) { viewModel.encerrarEnquete(id: confirmandoEncerrar) }
        } message: {
            Text("Os participantes deixam de votar e veem o resultado final")
        }
        .onChange(of: viewModel.alunoAberto) { aberto in
            guard aberto == nil, let id = voltarParaALista else { return }
            voltarParaALista = nil
            quemVotouId = id
        }
    }

    // MARK: - Início: botão e enquetes realizadas

    private var inicio: some View {
        VStack(alignment: .leading, spacing: 12) {
            botaoCriar
            rotulo("Realizadas · \(enquetes.realizadas.count)")
            ForEach(enquetes.realizadas) { cartaoDaRealizada($0) }
        }
    }

    private var botaoCriar: some View {
        VStack(alignment: .center, spacing: 12) {
            M3Botao(titulo: "Criar enquete", icone: "add") { erro = nil; tela = .criando }
                .disabled(!viewModel.isRoomOpen)
            if !viewModel.isRoomOpen {
                bannerDeErro("A sala está fechada. Não dá para abrir enquete até ela reabrir")
            }
        }
    }

    /// Centralizado no painel, igual ao de Participantes e Arquivos; o botão de criar fica junto, no meio.
    private var estadoVazio: some View {
        VStack(spacing: 10) {
            M3Icone(nome: "bar_chart", tamanho: 40)
                .foregroundColor(M3.onSurfaceVariant)
            Text("Nenhuma enquete realizada").m3(.titleMedium).foregroundColor(M3.onSurface)
            Text("As que você fizer nesta sessão aparecem aqui, com os resultados")
                .m3(.bodyMedium)
                .foregroundColor(M3.onSurfaceVariant)
                .multilineTextAlignment(.center)
            botaoCriar
                .padding(.top, 8)
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity)
    }

    /// Card de uma enquete realizada: situação, horário, pergunta e quem está na frente. Abre o detalhe.
    private func cartaoDaRealizada(_ e: Enquete) -> some View {
        Button { tela = .detalhe(e.id) } label: {
            VStack(alignment: .leading, spacing: 8) {
                HStack {
                    etiqueta(e.aberta ? "Aberta agora" : "Encerrada", fundo: e.aberta ? M3.primaryContainer : M3.surfaceContainerHigh,
                             texto: e.aberta ? M3.onPrimaryContainer : M3.onSurface)
                    Spacer(minLength: 8)
                    Text(e.abertaEm.formatted(date: .omitted, time: .shortened)).m3(.labelMedium).foregroundColor(M3.onSurfaceVariant)
                }
                Text(e.pergunta).m3(.titleSmall).foregroundColor(M3.onSurface)
                    .multilineTextAlignment(.leading)
                    .fixedSize(horizontal: false, vertical: true)
                Text(resumo(e)).m3(.bodySmall).foregroundColor(M3.onSurfaceVariant)
            }
            .frame(maxWidth: .infinity, alignment: .leading)
            .padding(12)
            .m3Superficie(e.aberta ? M3.surfaceContainerHigh : M3.surfaceContainer, canto: M3.Canto.grande)
        }
        .buttonStyle(.plain)
        .accessibilityElement(children: .combine)
        .accessibilityHint("Abre o resultado")
    }

    /// "Listas na frente · 5 de 6 votaram", ou o empate, ou "Nenhum voto".
    private func resumo(_ e: Enquete) -> String {
        let votaram = "\(e.votantes) de \(totalDeParticipantes(e)) votaram"
        let totais = e.totais
        guard let maior = totais.values.max(), maior > 0 else { return "Nenhum voto · \(votaram)" }
        let lideres = e.opcoes.filter { totais[$0.id] == maior }
        let quem = lideres.count == 1 ? "\(lideres[0].texto)\(e.aberta ? " na frente" : "")" : "Empate entre \(lideres.map(\.texto).joined(separator: ", "))"
        return "\(quem) · \(votaram)"
    }

    // MARK: - Criar

    private var criar: some View {
        VStack(alignment: .leading, spacing: 12) {
            if enquetes.temEnqueteAberta { dica("As enquetes abertas continuam abertas") }
            formulario()
        }
    }

    // MARK: - Detalhe

    private func detalhe(_ id: String) -> some View {
        VStack(alignment: .leading, spacing: 12) {
            if let e = enquetes.realizadas.first(where: { $0.id == id }) {
                if e.aberta { aberta(e) } else { encerrada(e) }
            } else {
                Text("Esta enquete não está mais na lista").m3(.bodyMedium).foregroundColor(M3.onSurfaceVariant)
            }
        }
    }

    // MARK: - Aberta

    private func aberta(_ e: Enquete) -> some View {
        VStack(alignment: .leading, spacing: 12) {
            cartaoDaPergunta(e, legenda: nil)
            barras(e)
            linhaDeVotaram(e)
            M3Divisor().padding(.vertical, 4)
            M3Botao(titulo: "Encerrar enquete", variante: .perigo) { confirmandoEncerrar = e.id }
        }
    }

    /// A turma da enquete (quem votou, quem não): por pessoa e pela presença registrada, não pelo
    /// que está conectado agora. Quem oscila de conexão continua sendo uma pessoa só.
    private func turma(_ e: Enquete) -> TurmaDaEnquete { e.turma(entre: viewModel.ledger.todos()) }

    private func totalDeParticipantes(_ e: Enquete) -> Int { turma(e).total }

    /// "5 de 6 votaram", só isso. Em enquete nominal, tocar abre o pop-up com todos e o status de cada um.
    /// Na anônima não há lista: saber quem faltou revelaria quem votou.
    @ViewBuilder
    private func linhaDeVotaram(_ e: Enquete) -> some View {
        let texto = Text("\(e.votantes) de \(turma(e).total) votaram").m3(.labelLarge).foregroundColor(M3.onSurfaceVariant)
        if e.anonima {
            texto
        } else {
            Button { quemVotouId = e.id } label: {
                HStack {
                    texto
                    Spacer(minLength: 8)
                    Text("Ver quem votou").m3(.labelLarge).foregroundColor(M3.primary)
                }
                .frame(maxWidth: .infinity, minHeight: 40, alignment: .leading)
                .contentShape(Rectangle())
            }
            .buttonStyle(.plain)
            .help("Ver quem votou e quem não votou")
            .accessibilityHint("Mostra quem votou e quem não votou")
        }
    }

    // MARK: - Pop-up: quem votou

    private func popupQuemVotou(_ id: String) -> some View {
        VStack(alignment: .leading, spacing: 8) {
            HStack {
                Text("Quem votou").m3(.titleLarge).foregroundColor(M3.onSurface)
                Spacer()
                M3BotaoDeIcone(icone: "close", variante: .padrao, tamanho: 40, ajuda: "Fechar") { quemVotouId = nil }
            }
            if let e = enquetes.realizadas.first(where: { $0.id == id }) {
                Text("\(e.votantes) de \(turma(e).total) votaram").m3(.bodyMedium).foregroundColor(M3.onSurfaceVariant)
                ScrollView {
                    VStack(spacing: 0) {
                        ForEach(linhasDoPopup(e), id: \.id) { linhaDoPopup($0) }
                    }
                }
            }
        }
        .padding(20)
        .frame(width: 380, height: 480)
        .background(M3.surface)
    }

    /// Quem não votou primeiro (é o que o anfitrião quer achar), depois quem votou, por nome.
    private func linhasDoPopup(_ e: Enquete) -> [(id: String, nome: String, votou: Bool, escolha: String)] {
        let faltaram = turma(e).naoVotaram.map { (id: $0.pessoaId, nome: $0.nome ?? "", votou: false, escolha: "") }
        let votaram = e.votos.keys
            .map { (id: $0, nome: viewModel.ledger.resumo(pessoaId: $0)?.nome ?? e.nomes[$0] ?? "", votou: true, escolha: e.escolha(de: $0)) }
            .sorted { $0.nome.localizedCaseInsensitiveCompare($1.nome) == .orderedAscending }
        return faltaram + votaram
    }

    /// Uma pessoa e o status dela; tocar fecha o pop-up e abre o perfil (o mesmo da lista de participantes).
    private func linhaDoPopup(_ item: (id: String, nome: String, votou: Bool, escolha: String)) -> some View {
        Button {
            // Ao fechar o perfil, a lista volta (ver `onChange` do `alunoAberto` no corpo).
            voltarParaALista = quemVotouId
            quemVotouId = nil
            viewModel.alunoAberto = item.id
        } label: {
            HStack(spacing: 10) {
                AvatarDeIniciais(nome: item.nome)   // o mesmo avatar (e a mesma cor) da lista de participantes
                VStack(alignment: .leading, spacing: 0) {
                    Text(item.nome).m3(.bodyMedium).foregroundColor(M3.onSurface).lineLimit(1)
                    // No que a pessoa votou (várias opções, separadas por vírgula, na múltipla escolha).
                    if !item.escolha.isEmpty {
                        Text(item.escolha).m3(.bodySmall).foregroundColor(M3.onSurfaceVariant).lineLimit(2)
                    }
                }
                Spacer(minLength: 8)
                Text(item.votou ? "Votou" : "Não votou")
                    .m3(.labelLarge)
                    .foregroundColor(item.votou ? M3.onSurfaceVariant : M3.onSurface)
            }
            .padding(.vertical, 8)
            .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
    }

    // MARK: - Encerrada

    private func encerrada(_ e: Enquete) -> some View {
        VStack(alignment: .leading, spacing: 12) {
            cartaoDaPergunta(e, legenda: "Encerrada")
            barras(e)
            linhaDeVotaram(e)
        }
    }

    // MARK: - Peças

    private func cartaoDaPergunta(_ e: Enquete, legenda: String?) -> some View {
        VStack(alignment: .leading, spacing: 8) {
            if let legenda { Text(legenda).m3(.labelMedium).foregroundColor(M3.onSurfaceVariant) }
            Text(e.pergunta).m3(.titleSmall).foregroundColor(M3.onSurface)
                .fixedSize(horizontal: false, vertical: true)
            HStack(spacing: 8) {
                etiqueta(e.tipo, fundo: M3.surfaceContainerHigh, texto: M3.onSurface)
                etiqueta(e.anonima ? "Votos anônimos" : "Nominal",
                         fundo: e.anonima ? M3.primaryContainer : M3.tertiaryContainer,
                         texto: e.anonima ? M3.onPrimaryContainer : M3.onTertiaryContainer)
            }
        }
        .frame(maxWidth: .infinity, alignment: .leading)
        .padding(12)
        .m3Superficie(M3.surfaceContainer, canto: M3.Canto.grande)
    }

    private func etiqueta(_ texto: String, fundo: Color, texto cor: Color) -> some View {
        Text(texto)
            .m3(.labelMedium)
            .foregroundColor(cor)
            .padding(.horizontal, 8)
            .frame(height: 20)
            .background(Capsule().fill(fundo))
    }

    private func barras(_ e: Enquete) -> some View {
        let totais = e.totais
        return VStack(spacing: 12) {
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
                            Capsule().fill(M3.secondaryContainer)
                            Capsule().fill(M3.primary).frame(width: g.size.width * CGFloat(p) / 100)
                        }
                    }
                    .frame(height: 8)
                    .animation(reduzirMovimento ? nil : M3.Mola.lenta, value: p)
                    .accessibilityHidden(true)
                }
                .accessibilityElement(children: .ignore)
                .accessibilityLabel(o.texto)
                .accessibilityValue("\(n) \(n == 1 ? "voto" : "votos"), \(p) por cento")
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

    /// Qualquer edição apaga o erro antigo: ele só vale para o que foi enviado.
    private var assinaturaDoRascunho: String {
        let r = viewModel.rascunhoDaEnquete
        return r.pergunta + "\u{1}" + r.campos.map(\.texto).joined(separator: "\u{1}") + "\(r.campos.count)"
    }

    private var erroNaPergunta: Bool { erro == .semPergunta || erro == .perguntaLonga }

    /// Campos de opção com problema: os vazios (poucas opções) ou os repetidos.
    private func opcaoComErro(_ c: RascunhoDaEnquete.Campo) -> Bool {
        let texto = c.texto.trimmingCharacters(in: .whitespacesAndNewlines)
        switch erro {
        case .poucasOpcoes?: return texto.isEmpty
        case .opcoesRepetidas?:
            return viewModel.rascunhoDaEnquete.campos.filter {
                $0.texto.trimmingCharacters(in: .whitespacesAndNewlines).localizedCaseInsensitiveCompare(texto) == .orderedSame
            }.count > 1
        case .opcaoLonga?, .muitasOpcoes?: return true
        default: return false
        }
    }

    private func formulario() -> some View {
        let r = viewModel.rascunhoDaEnquete
        let noLimite = r.pergunta.count >= EnqueteManagerService.maxPergunta
        return VStack(alignment: .leading, spacing: 8) {
            rotulo("Pergunta")
            campo("Ex.: Qual linguagem vamos ver primeiro?", rotuloDeAcessibilidade: "Pergunta", chave: "pergunta",
                  texto: $viewModel.rascunhoDaEnquete.pergunta, linhas: 2...4, comErro: erroNaPergunta)
                .onChange(of: viewModel.rascunhoDaEnquete.pergunta) { novo in
                    if novo.count > EnqueteManagerService.maxPergunta {
                        viewModel.rascunhoDaEnquete.pergunta = String(novo.prefix(EnqueteManagerService.maxPergunta))
                    }
                }
            HStack(alignment: .top, spacing: 8) {
                if erroNaPergunta, let erro { apoioDeErro(erro.mensagem) }
                Spacer(minLength: 0)
                Text(noLimite ? "Limite de \(EnqueteManagerService.maxPergunta) caracteres" : "\(r.pergunta.count)/\(EnqueteManagerService.maxPergunta)")
                    .m3(.labelSmall)
                    .foregroundColor(noLimite ? M3.error : M3.onSurfaceVariant)
            }

            rotulo("Opções (\(EnqueteManagerService.minOpcoes) a \(EnqueteManagerService.maxOpcoes))")
            ForEach($viewModel.rascunhoDaEnquete.campos) { $c in
                let numero = (viewModel.rascunhoDaEnquete.campos.firstIndex { $0.id == c.id } ?? 0) + 1
                VStack(alignment: .trailing, spacing: 4) {
                    HStack(spacing: 4) {
                        campo("Opção \(numero)", rotuloDeAcessibilidade: "Opção \(numero)", chave: c.id.uuidString,
                              texto: $c.texto, comErro: opcaoComErro(c))
                            .onChange(of: c.texto) { novo in
                                if novo.count > EnqueteManagerService.maxOpcao { c.texto = String(novo.prefix(EnqueteManagerService.maxOpcao)) }
                            }
                        if viewModel.rascunhoDaEnquete.campos.count > EnqueteManagerService.minOpcoes {
                            M3BotaoDeIcone(icone: "close", variante: .padrao, tamanho: 40, ajuda: "Remover opção \(numero)") {
                                viewModel.rascunhoDaEnquete.campos.removeAll { $0.id == c.id }
                            }
                        }
                    }
                    // O contador só aparece perto do limite: a opção é curta e o texto não é cortado em silêncio.
                    if c.texto.count >= EnqueteManagerService.maxOpcao * 3 / 4 {
                        Text(c.texto.count >= EnqueteManagerService.maxOpcao
                             ? "Limite de \(EnqueteManagerService.maxOpcao) caracteres"
                             : "\(c.texto.count)/\(EnqueteManagerService.maxOpcao)")
                            .m3(.labelSmall)
                            .foregroundColor(c.texto.count >= EnqueteManagerService.maxOpcao ? M3.error : M3.onSurfaceVariant)
                    }
                }
            }
            if let erro, !erroNaPergunta { apoioDeErro(erro.mensagem) }
            if viewModel.rascunhoDaEnquete.campos.count < EnqueteManagerService.maxOpcoes {
                M3Botao(titulo: "Adicionar opção", icone: "add", variante: .texto, altura: 48) { viewModel.rascunhoDaEnquete.campos.append(.init()) }
            }

            M3LinhaDeAlternancia(titulo: "Múltipla escolha", ligado: $viewModel.rascunhoDaEnquete.multipla).padding(.horizontal, -8)
            M3LinhaDeAlternancia(titulo: "Votos anônimos", ligado: $viewModel.rascunhoDaEnquete.anonima).padding(.horizontal, -8)

            M3Botao(titulo: "Abrir enquete") { abrir() }.padding(.top, 4)
        }
        .onChange(of: assinaturaDoRascunho) { _ in erro = nil }
    }

    /// Texto de apoio de erro do Material: ícone e mensagem na cor de erro, junto do campo.
    private func apoioDeErro(_ mensagem: String) -> some View {
        HStack(alignment: .firstTextBaseline, spacing: 4) {
            M3Icone(nome: "error", tamanho: 14, preenchido: true)
            Text(mensagem).m3(.labelSmall).fixedSize(horizontal: false, vertical: true)
        }
        .foregroundColor(M3.error)
        .accessibilityElement(children: .combine)
    }

    /// Aviso da sala fechada (fora do formulário): banner do Material.
    private func bannerDeErro(_ mensagem: String) -> some View {
        HStack(alignment: .center, spacing: 12) {
            M3Icone(nome: "error", tamanho: 20, preenchido: true)
            Text(mensagem).m3(.bodyMedium).fixedSize(horizontal: false, vertical: true)
            Spacer(minLength: 0)
        }
        .foregroundColor(M3.onErrorContainer)
        .padding(.horizontal, 12)
        .padding(.vertical, 8)
        .m3Superficie(M3.errorContainer, canto: M3.Canto.medio)
    }

    private func rotulo(_ texto: String) -> some View {
        Text(texto).m3(.labelMedium).foregroundColor(M3.onSurfaceVariant).padding(.top, 4)
    }

    /// Campo de texto: 48pt de altura, contorno de 1pt e, com foco ou erro, de 2pt (primário ou de erro).
    private func campo(_ dica: String, rotuloDeAcessibilidade: String, chave: String, texto: Binding<String>,
                       linhas: ClosedRange<Int> = 1...1, comErro: Bool = false) -> some View {
        let focado = emFoco == chave
        let cor = comErro ? M3.error : (focado ? M3.primary : M3.outline)
        return TextField(dica, text: texto, axis: .vertical)
            .textFieldStyle(.plain)
            .lineLimit(linhas)
            .focused($emFoco, equals: chave)
            .m3(.bodyMedium)
            .foregroundColor(M3.onSurface)
            .padding(.horizontal, 12)
            .padding(.vertical, 12)
            .frame(minHeight: 48)
            .overlay(RoundedRectangle(cornerRadius: M3.Canto.pequeno, style: .continuous)
                .stroke(cor, lineWidth: focado || comErro ? 2 : 1))
            .accessibilityLabel(rotuloDeAcessibilidade)
    }

    private func abrir() {
        let r = viewModel.rascunhoDaEnquete
        if let falha = viewModel.abrirEnquete(pergunta: r.pergunta, opcoes: r.campos.map(\.texto), multipla: r.multipla, anonima: r.anonima) {
            erro = falha
            // O foco vai para o campo problemático, onde a mensagem aparece.
            emFoco = (falha == .semPergunta || falha == .perguntaLonga)
                ? "pergunta" : r.campos.first(where: { opcaoComErro($0) })?.id.uuidString
            return
        }
        erro = nil
        viewModel.rascunhoDaEnquete = RascunhoDaEnquete()
        if let nova = enquetes.atual { tela = .detalhe(nova.id) }
    }
}
