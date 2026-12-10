import SwiftUI

/// As áreas do painel lateral do professor.
public enum AbaDoPainel: String, CaseIterable, Identifiable {
    case apresentar, alunos, chat, arquivos, enquete, jogo, ferramentas, configuracoes

    public var id: String { rawValue }

    /// As áreas recolhidas no botão "Ferramentas" (o chat e "Escolher tela" ficam soltos na barra).
    var ehFerramenta: Bool { [.alunos, .arquivos, .enquete, .jogo, .configuracoes].contains(self) }
    /// O botão "Ferramentas" fica marcado em qualquer uma delas e na própria lista.
    var pertenceAFerramentas: Bool { self == .ferramentas || ehFerramenta }

    var titulo: String {
        switch self {
        case .apresentar: return "Escolher tela"
        case .alunos: return "Participantes"
        case .chat: return "Chat da transmissão"
        case .arquivos: return "Arquivos"
        case .enquete: return "Enquetes"
        case .jogo: return "Jogos"
        case .ferramentas: return "Ferramentas"
        case .configuracoes: return "Configurações"
        }
    }
}

/// Painel lateral do professor: um cartão de cantos grandes com uma área de cada vez,
/// título e botão de fechar — o desenho dos painéis de Pessoas e Chat do Google Meet.
///
/// Uma área por vez dá a cada uma a altura inteira. Antes eram painéis empilhados, e a
/// lista cortava e o chat mal mostrava três mensagens.
struct SidePanelView: View {
    @ObservedObject var viewModel: MainViewModel
    @ObservedObject var clientManager: ClientManagerService
    @ObservedObject var captureService: ScreenCaptureService
    let aba: AbaDoPainel
    let irPara: (AbaDoPainel) -> Void
    let fechar: () -> Void

    var body: some View {
        VStack(spacing: 0) {
            // A enquete tem telas próprias e desenha o cabeçalho dela (título e voltar mudam).
            if aba != .enquete {
                CabecalhoDoPainel(titulo: aba.titulo, voltar: aba.ehFerramenta ? { irPara(.ferramentas) } : nil, fechar: fechar)
            }

            Group {
                switch aba {
                case .apresentar:
                    SourcePickerView(recorder: captureService)
                case .alunos:
                    StudentListView(clientManager: clientManager, viewModel: viewModel)
                case .chat:
                    ChatPanelView(viewModel: viewModel)
                case .arquivos:
                    SharedFilesPanelView(viewModel: viewModel)
                case .enquete:
                    EnquetePanelView(viewModel: viewModel, voltarAFerramentas: { irPara(.ferramentas) }, fechar: fechar)
                case .configuracoes:
                    ConfiguracoesDeRecebimentoView(viewModel: viewModel)
                case .ferramentas:
                    FerramentasPanelView(viewModel: viewModel, clientManager: clientManager, abrir: irPara)
                case .jogo:
                    JogoPanelView(viewModel: viewModel)
                }
            }
            .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .top)
            .transition(.opacity)
        }
        .m3Superficie(M3.surface, canto: M3.Canto.extraGrande)
        .id(aba)
    }
}

/// Título do painel e botão de fechar; com `voltar`, uma seta à esquerda leva à tela anterior.
struct CabecalhoDoPainel: View {
    let titulo: String
    let voltar: (() -> Void)?
    let fechar: () -> Void

    var body: some View {
        HStack(spacing: 4) {
            if let voltar {
                // Só há a seta para a direita na fonte de ícones do app: girada 180° vira "voltar".
                M3BotaoDeIcone(icone: "arrow_forward", variante: .padrao, tamanho: 40, ajuda: "Voltar", acao: voltar)
                    .rotationEffect(.degrees(180))
            }
            Text(titulo)
                .m3(.titleLarge)
                .foregroundColor(M3.onSurface)
            Spacer()
            M3BotaoDeIcone(icone: "close", variante: .padrao, tamanho: 40, ajuda: "Fechar o painel (⌥⌘I)", acao: fechar)
        }
        .padding(.leading, voltar == nil ? 24 : 12)
        .padding(.trailing, 12)
        .padding(.top, 12)
        .padding(.bottom, 4)
    }
}
