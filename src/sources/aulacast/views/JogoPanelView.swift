import SwiftUI

/// Painel do Vinte-e-um (ADR-013): liga e desliga o jogo da sala de espera e mostra, mesa a mesa, o que está
/// rolando: as cartas da banca e de cada jogador, a aposta, o total e o estado. As setas e os pontos trocam de mesa.
/// Embaixo, quantos jogam por mesa, a fila e o ranking de quem mais ganhou nesta aula.
struct JogoPanelView: View {
    @ObservedObject var viewModel: MainViewModel
    @ObservedObject var jogo: JogoManagerService
    @Environment(\.accessibilityReduceMotion) private var reduzirMovimento
    /// Posição na lista de mesas (ordenada pelo número), não o número da mesa.
    @State private var mesaAtual = 0
    @State private var paraFrente = true

    init(viewModel: MainViewModel) {
        self.viewModel = viewModel
        self.jogo = viewModel.jogo
    }

    private var mesas: [JogoManagerService.Mesa] { jogo.mesas.values.sorted { $0.id < $1.id } }

    var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 12) {
                M3LinhaDeAlternancia(
                    titulo: "Vinte-e-um",
                    icone: "carta",
                    ligado: Binding(get: { jogo.habilitado }, set: { viewModel.definirJogoHabilitado($0) })
                )
                .padding(.horizontal, -8)
                .disabled(!viewModel.podeLigarOJogo && !jogo.habilitado)
                // Ao vivo o jogo fica desligado; na pausa dá para ligar, e ele acaba quando a transmissão volta.
                if viewModel.isStreaming {
                    Text(viewModel.isPaused ? "Ligado na pausa, o jogo acaba quando a transmissão voltar" : "Para ligar o jogo, pause a transmissão")
                        .m3(.bodySmall).foregroundColor(M3.onSurfaceVariant)
                }

                // Desligado, só o interruptor: mesas, ajuste, fila e ranking são do jogo ligado.
                if jogo.habilitado {
                    if mesas.isEmpty { semMesas } else { carrossel }
                    cartao { lugaresPorMesa }
                    if !jogo.fila.isEmpty { cartao { filaDeEspera } }
                    ranking
                }
            }
            .animation(reduzirMovimento ? nil : M3.Mola.padrao, value: jogo.habilitado)
            .padding(.horizontal, 16)
            .padding(.bottom, 16)
        }
        .onChange(of: jogo.mesas.count) { n in
            if mesaAtual > max(0, n - 1) { mesaAtual = max(0, n - 1) }
        }
    }

    // MARK: Mesas

    private var semMesas: some View {
        VStack(spacing: 8) {
            M3Icone(nome: "carta", tamanho: 32).foregroundColor(Feltro.textoSuave)
            Text("Nenhuma mesa jogando").m3(.titleSmall).foregroundColor(Feltro.texto)
        }
        .frame(maxWidth: .infinity)
        .padding(.vertical, 24)
        .background(RoundedRectangle(cornerRadius: 24, style: .continuous).fill(Feltro.fundo))
        .overlay(RoundedRectangle(cornerRadius: 24, style: .continuous).strokeBorder(Feltro.borda, lineWidth: 2))
    }

    private var carrossel: some View {
        let lista = mesas
        let i = min(mesaAtual, lista.count - 1)
        return VStack(spacing: 10) {
            ZStack {
                mesa(lista[i])
                    .id(lista[i].id)
                    .transition(reduzirMovimento ? .opacity : .asymmetric(
                        insertion: .move(edge: paraFrente ? .trailing : .leading).combined(with: .opacity),
                        removal: .move(edge: paraFrente ? .leading : .trailing).combined(with: .opacity)))
            }
            .clipped()
            if lista.count > 1 {
                HStack(spacing: 8) {
                    botaoDeSeta(esquerda: true, ativo: i > 0) { irPara(i - 1) }
                    VStack(spacing: 6) {
                        HStack(spacing: 6) {
                            ForEach(lista.indices, id: \.self) { k in
                                Button { irPara(k) } label: {
                                    Capsule()
                                        .fill(k == i ? M3.primary : M3.outline.opacity(0.6))
                                        .frame(width: k == i ? 20 : 8, height: 8)
                                        .padding(.vertical, 6)
                                }
                                .buttonStyle(.plain)
                                .accessibilityLabel("Mesa \(lista[k].id)")
                                .accessibilityAddTraits(k == i ? .isSelected : [])
                            }
                        }
                        Text("Mesa \(i + 1) de \(lista.count)").m3(.bodySmall).foregroundColor(M3.onSurfaceVariant)
                    }
                    .frame(maxWidth: .infinity)
                    botaoDeSeta(esquerda: false, ativo: i < lista.count - 1) { irPara(i + 1) }
                }
            }
        }
    }

    private func irPara(_ k: Int) {
        guard k != mesaAtual, k >= 0, k < jogo.mesas.count else { return }
        paraFrente = k > mesaAtual
        withAnimation(reduzirMovimento ? nil : M3.Mola.padrao) { mesaAtual = k }
    }

    private func botaoDeSeta(esquerda: Bool, ativo: Bool, _ acao: @escaping () -> Void) -> some View {
        Button(action: acao) {
            TracoSimples()
                .scaleEffect(x: esquerda ? 1 : -1)
                .frame(width: 22, height: 22)
                .foregroundColor(M3.onSurface)
                .frame(width: 40, height: 40)
                .background(Circle().fill(M3.surfaceContainerHigh))
        }
        .buttonStyle(.plain)
        .disabled(!ativo)
        .opacity(ativo ? 1 : 0.38)
        .accessibilityLabel(esquerda ? "Mesa anterior" : "Próxima mesa")
    }

    private func mesa(_ m: JogoManagerService.Mesa) -> some View {
        VStack(spacing: 10) {
            HStack(spacing: 8) {
                Text("Mesa \(m.id)").m3(.titleMedium).foregroundColor(Feltro.texto)
                Text("rodada \(m.rodada)").m3(.bodySmall).foregroundColor(Feltro.textoSuave)
                Spacer(minLength: 0)
                Text(fase(m.fase))
                    .m3(.labelMedium).foregroundColor(Feltro.texto)
                    .padding(.horizontal, 10).frame(height: 24)
                    .background(Capsule().fill(Color.black.opacity(0.28)))
            }
            VStack(spacing: 4) {
                Text("BANCA").m3(.labelSmall).tracking(0.6).foregroundColor(Feltro.textoSuave)
                if m.banca.isEmpty {
                    Text("Cartas saem depois das apostas").m3(.bodySmall).foregroundColor(Feltro.textoSuave).frame(height: CartaNaMesa.altura)
                } else {
                    leque(m.banca, ocultarSegunda: !m.revelada)
                    Text(totalDaBanca(m)).m3(.bodySmall).foregroundColor(Feltro.texto)
                }
            }
            Text(m.mensagem)
                .m3(.labelMedium)
                .foregroundColor(M3Fixas.naVezTexto)
                .lineLimit(1)
                .padding(.horizontal, 12).frame(height: 26)
                .background(Capsule().fill(M3Fixas.naVez))
            LazyVGrid(columns: [GridItem(.flexible(), spacing: 8), GridItem(.flexible(), spacing: 8)], spacing: 8) {
                ForEach(Array(m.assentos.enumerated()), id: \.element.pessoaId) { k, a in
                    assento(a, naVez: m.fase == .jogando && m.vez == k, fase: m.fase)
                }
            }
        }
        .padding(14)
        .background(RoundedRectangle(cornerRadius: 24, style: .continuous).fill(Feltro.fundo))
        .overlay(RoundedRectangle(cornerRadius: 24, style: .continuous).strokeBorder(Feltro.borda, lineWidth: 2))
        .accessibilityElement(children: .contain)
        .accessibilityLabel("Mesa \(m.id), \(fase(m.fase))")
    }

    private func assento(_ a: JogoManagerService.Assento, naVez: Bool, fase: JogoManagerService.Fase) -> some View {
        let (estado, fundo, texto) = situacao(a, naVez: naVez, fase: fase)
        return VStack(alignment: .leading, spacing: 6) {
            HStack(spacing: 6) {
                avatar(a.nome, id: a.pessoaId, tamanho: 24)
                Text(a.nome).m3(.labelLarge).foregroundColor(Feltro.texto).lineLimit(1).truncationMode(.tail)
                Spacer(minLength: 0)
                HStack(spacing: 3) {
                    Circle().fill(a.aposta > 0 ? M3Fixas.ficha : Color.clear)
                        .overlay(Circle().strokeBorder(Color.black.opacity(0.25), lineWidth: 2))
                        .frame(width: 10, height: 10)
                    Text(a.aposta > 0 ? "\(a.aposta)" : "–").m3(.labelMedium).foregroundColor(Feltro.texto)
                }
                .accessibilityElement(children: .ignore)
                .accessibilityLabel(a.aposta > 0 ? "aposta \(a.aposta)" : "sem aposta")
            }
            if a.cartas.isEmpty {
                HStack(spacing: 4) {
                    ForEach(0..<2, id: \.self) { _ in
                        RoundedRectangle(cornerRadius: 5)
                            .strokeBorder(Feltro.textoSuave.opacity(0.5), style: StrokeStyle(lineWidth: 1.5, dash: [4, 3]))
                            .frame(width: CartaNaMesa.largura, height: CartaNaMesa.altura)
                    }
                }
                .accessibilityHidden(true)
            } else {
                leque(a.cartas, ocultarSegunda: false)
            }
            HStack(spacing: 6) {
                Text(a.cartas.isEmpty ? "–" : valorDaMao(a.cartas).rotulo)
                    .m3(.titleMedium).foregroundColor(.white).lineLimit(1)
                Text(estado)
                    .m3(.labelSmall).foregroundColor(texto).lineLimit(1)
                    .padding(.horizontal, 8).frame(height: 22)
                    .background(Capsule().fill(fundo))
                Spacer(minLength: 0)
            }
        }
        .padding(.horizontal, 10).padding(.vertical, 8)
        .background(RoundedRectangle(cornerRadius: 16, style: .continuous).fill(Color.black.opacity(0.26)))
        .overlay(RoundedRectangle(cornerRadius: 16, style: .continuous).strokeBorder(naVez ? M3Fixas.naVez : Color.clear, lineWidth: 2))
        .opacity(a.ausente ? 0.5 : 1)
        .accessibilityElement(children: .combine)
    }

    /// Cartas em leque, sobrepostas. A segunda da banca fica virada até a revelação.
    private func leque(_ cartas: [Carta], ocultarSegunda: Bool) -> some View {
        HStack(spacing: -10) {
            ForEach(Array(cartas.enumerated()), id: \.offset) { k, c in
                CartaNaMesa(carta: k == 1 && ocultarSegunda ? nil : c)
            }
        }
        .frame(height: CartaNaMesa.altura)
        .accessibilityElement(children: .ignore)
        .accessibilityLabel(cartas.enumerated().map { k, c in
            k == 1 && ocultarSegunda ? "carta virada" : "\(c.valor) de \(CartaNaMesa.nomeDoNaipe(c.naipe))"
        }.joined(separator: ", "))
    }

    private func totalDaBanca(_ m: JogoManagerService.Mesa) -> String {
        m.revelada ? valorDaMao(m.banca).rotulo : "\(m.banca[0].pontos) + ?"
    }

    private func fase(_ f: JogoManagerService.Fase) -> String {
        switch f {
        case .apostando: return "Apostas"
        case .jogando: return "Jogando"
        case .banca: return "Vez da banca"
        case .fim: return "Fim da rodada"
        }
    }

    /// Texto do estado do jogador e as cores do chip, que ficam iguais no tema claro e no escuro (a mesa é verde nos dois).
    private func situacao(_ a: JogoManagerService.Assento, naVez: Bool, fase: JogoManagerService.Fase) -> (String, Color, Color) {
        let neutro = (Color.white.opacity(0.16), Color.white)
        if a.ausente || a.estado == .saiu { return ("Saiu", neutro.0, neutro.1) }
        if a.castigo > 0 { return ("Espera a rodada", Color.black.opacity(0.3), Feltro.textoSuave) }
        switch fase {
        case .apostando:
            return a.aposta > 0 ? ("Apostou", neutro.0, neutro.1) : ("Apostando", Color.black.opacity(0.3), Feltro.textoSuave)
        case .fim:
            guard a.participa, let d = a.desfecho else { return ("Fora da rodada", Color.black.opacity(0.3), Feltro.textoSuave) }
            switch d {
            case .blackjack: return ("Blackjack +\(a.delta)", M3Fixas.ouro, M3Fixas.ouroTexto)
            case .vitoria: return ("Ganhou +\(a.delta)", M3Fixas.ganhou, M3Fixas.ganhouTexto)
            case .empate: return ("Empate", neutro.0, neutro.1)
            case .derrota: return ("Perdeu \(menos(a.delta))", M3Fixas.perdeu, M3Fixas.perdeuTexto)
            case .estouro: return ("Estourou \(menos(a.delta))", M3Fixas.estourou, M3Fixas.estourouTexto)
            }
        case .jogando, .banca:
            if !a.participa { return ("Fora da rodada", Color.black.opacity(0.3), Feltro.textoSuave) }
            if naVez { return ("Na vez", M3Fixas.naVez, M3Fixas.naVezTexto) }
            switch a.estado {
            case .blackjack: return ("Blackjack", M3Fixas.ouro, M3Fixas.ouroTexto)
            case .estourou: return ("Estourou", M3Fixas.estourou, M3Fixas.estourouTexto)
            case .parou: return ("Parou", neutro.0, neutro.1)
            default: return ("Aguardando", Color.black.opacity(0.3), Feltro.textoSuave)
            }
        }
    }

    /// "−30" com o sinal de menos tipográfico (o hífen fica curto ao lado dos números).
    private func menos(_ v: Int) -> String { v < 0 ? "−\(-v)" : "\(v)" }

    // MARK: Ajuste, fila e ranking

    private var lugaresPorMesa: some View {
        HStack(spacing: 12) {
            Text("Jogadores por mesa").m3(.titleSmall).foregroundColor(M3.onSurface).lineLimit(1).fixedSize()
            Spacer(minLength: 0)
            botaoDoPasso(icone: "remove", ajuda: "Menos um jogador por mesa", ativo: jogo.lugares > JogoManagerService.lugaresPermitidos.lowerBound) {
                jogo.definirLugares(jogo.lugares - 1)
            }
            Text("\(jogo.lugares)")
                .m3(.titleLarge).foregroundColor(M3.onSurface)
                .frame(width: 24)
                .accessibilityLabel("\(jogo.lugares) jogadores por mesa")
            botaoDoPasso(icone: "add", ajuda: "Mais um jogador por mesa", ativo: jogo.lugares < JogoManagerService.lugaresPermitidos.upperBound) {
                jogo.definirLugares(jogo.lugares + 1)
            }
        }
        .padding(.horizontal, 16).padding(.vertical, 10)
    }

    private func botaoDoPasso(icone: String, ajuda: String, ativo: Bool, _ acao: @escaping () -> Void) -> some View {
        Button(action: acao) {
            M3Icone(nome: icone, tamanho: 22)
                .foregroundColor(M3.onSurface)
                .frame(width: 40, height: 40)
                .background(Circle().fill(M3.surfaceContainerHigh))
        }
        .buttonStyle(.plain)
        .disabled(!ativo)
        .opacity(ativo ? 1 : 0.38)
        .help(ajuda)
        .accessibilityLabel(ajuda)
    }

    private var filaDeEspera: some View {
        HStack(spacing: 12) {
            M3Icone(nome: "group", tamanho: 22).foregroundColor(M3.onSurfaceVariant)
            Text("\(jogo.fila.count) na fila").m3(.titleSmall).foregroundColor(M3.onSurface)
            Spacer(minLength: 0)
            HStack(spacing: -8) {
                ForEach(Array(jogo.fila.prefix(4).enumerated()), id: \.offset) { _, p in
                    avatar(p.nome, id: p.pessoaId, tamanho: 28)
                        .overlay(Circle().strokeBorder(M3.surfaceContainer, lineWidth: 2))
                }
            }
            .accessibilityHidden(true)
        }
        .padding(.horizontal, 16).frame(minHeight: 56)
    }

    private var ranking: some View {
        VStack(alignment: .leading, spacing: 8) {
            HStack {
                Text("Ranking").m3(.labelLarge).foregroundColor(M3.onSurfaceVariant)
                Spacer()
                if !jogo.resumo.ranking.isEmpty {
                    M3Botao(titulo: "Zerar ranking", icone: "refresh", variante: .texto, altura: 36) { jogo.zerarRanking() }
                }
            }
            .padding(.leading, 4).padding(.top, 8)
            if jogo.resumo.ranking.isEmpty {
                Text("Ninguém jogou ainda").m3(.bodyMedium).foregroundColor(M3.onSurfaceVariant).padding(.leading, 4)
            } else {
                cartao {
                    VStack(spacing: 0) {
                        ForEach(jogo.resumo.ranking.prefix(10)) { linha in
                            HStack(spacing: 12) {
                                Text("\(linha.posicao)").m3(.labelLarge).foregroundColor(M3.onSurfaceVariant).frame(width: 20, alignment: .leading)
                                avatar(linha.nome, id: linha.pessoaId, tamanho: 32)
                                Text(linha.nome).m3(.bodyLarge).foregroundColor(M3.onSurface).lineLimit(1)
                                Spacer(minLength: 0)
                                Text(linha.ganhos > 0 ? "+\(linha.ganhos)" : "\(linha.ganhos)")
                                    .m3(.labelLarge)
                                    .foregroundColor(linha.ganhos >= 0 ? M3.tertiary : M3.error)
                            }
                            .padding(.horizontal, 16).frame(height: 52)
                        }
                    }
                }
            }
        }
    }

    // MARK: Peças

    private func cartao<C: View>(@ViewBuilder _ conteudo: () -> C) -> some View {
        conteudo()
            .frame(maxWidth: .infinity, alignment: .leading)
            .background(RoundedRectangle(cornerRadius: 20, style: .continuous).fill(M3.surfaceContainer))
    }

    private static let coresDeAvatar: [UInt32] = [0x004A77, 0x5B3A8C, 0x7A4A00, 0x7A2F4A, 0x0842A0, 0x3F5F00]

    private func avatar(_ nome: String, id: String, tamanho: CGFloat) -> some View {
        let n = id.unicodeScalars.reduce(0) { $0 &+ Int($1.value) }
        let cor = Self.coresDeAvatar[n % Self.coresDeAvatar.count]
        return Text(String(nome.prefix(1)).uppercased())
            .font(M3Tipo.fonte(tamanho: tamanho * 0.45, peso: 500))
            .foregroundColor(Color(red: 0.89, green: 0.89, blue: 0.89))
            .frame(width: tamanho, height: tamanho)
            .background(Circle().fill(Color(rgb: cor)))
            .accessibilityHidden(true)
    }
}

/// Uma carta de baralho na mesa: branca com valor e naipe, ou o verso azul quando está virada (`carta == nil`).
struct CartaNaMesa: View {
    let carta: Carta?
    static let largura: CGFloat = 28
    static let altura: CGFloat = 38

    static func simbolo(_ n: Naipe) -> String {
        switch n { case .espadas: return "♠"; case .copas: return "♥"; case .ouros: return "♦"; case .paus: return "♣" }
    }
    static func nomeDoNaipe(_ n: Naipe) -> String {
        switch n { case .espadas: return "espadas"; case .copas: return "copas"; case .ouros: return "ouros"; case .paus: return "paus" }
    }

    var body: some View {
        let forma = RoundedRectangle(cornerRadius: 5, style: .continuous)
        Group {
            if let c = carta {
                // Valor e naipe no canto, como no baralho: no leque, a carta de cima não os esconde.
                VStack(spacing: -1) {
                    Text(c.valor).font(.system(size: 11, weight: .bold)).fixedSize()
                    Text(Self.simbolo(c.naipe)).font(.system(size: 11))
                }
                .padding(.leading, 3).padding(.top, 2)
                .frame(width: Self.largura, height: Self.altura, alignment: .topLeading)
                .foregroundColor(c.naipe == .copas || c.naipe == .ouros ? Color(rgb: 0xC5221F) : Color(rgb: 0x1F1F1F))
                .background(forma.fill(Color(rgb: 0xFAFAF7)))
            } else {
                forma.fill(Color(rgb: 0x0842A0))
                    .overlay(forma.inset(by: 3).strokeBorder(Color(rgb: 0xD3E3FD).opacity(0.7), lineWidth: 1.5))
                    .frame(width: Self.largura, height: Self.altura)
            }
        }
        .shadow(color: .black.opacity(0.45), radius: 1.5, y: 1)
    }
}

/// Cores da mesa de feltro: as mesmas no tema claro e no escuro.
private enum Feltro {
    static let fundo = Color(rgb: 0x0F5223)
    static let borda = Color(rgb: 0x6DD58C).opacity(0.35)
    static let texto = Color(rgb: 0xE7F6EC)
    static let textoSuave = Color(rgb: 0xC4EED0)
}

private enum M3Fixas {
    static let naVez = Color(rgb: 0xA8C7FA)
    static let naVezTexto = Color(rgb: 0x062E6F)
    static let ficha = Color(rgb: 0xF6C453)
    static let ouro = Color(rgb: 0xF6C453)
    static let ouroTexto = Color(rgb: 0x3A2A00)
    static let ganhou = Color(rgb: 0xC4EED0)
    static let ganhouTexto = Color(rgb: 0x0F5223)
    static let perdeu = Color(rgb: 0xF2B8B5)
    static let perdeuTexto = Color(rgb: 0x601410)
    static let estourou = Color(rgb: 0x8C1D18)
    static let estourouTexto = Color(rgb: 0xF9DEDC)
}

private extension Color {
    init(rgb: UInt32) {
        self.init(red: Double((rgb >> 16) & 0xFF) / 255, green: Double((rgb >> 8) & 0xFF) / 255, blue: Double(rgb & 0xFF) / 255)
    }
}
