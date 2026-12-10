import SwiftUI

/// Lista das ferramentas recolhidas no botão "Ferramentas" (como as "Ferramentas de reunião" do Meet):
/// um cartão por ferramenta, com ícone, título, uma linha de descrição, aviso e seta.
struct FerramentasPanelView: View {
    @ObservedObject var viewModel: MainViewModel
    @ObservedObject var clientManager: ClientManagerService
    let abrir: (AbaDoPainel) -> Void

    private var linhas: [LinhaDoAluno] { viewModel.linhasDosAlunos }
    private var abertas: [Enquete] { viewModel.enquetes.abertas }
    private var maos: Int { linhas.filter(\.maoLevantada).count }

    var body: some View {
        ScrollView {
            VStack(spacing: 8) {
                cartao(.alunos, icone: "group", titulo: "Participantes",
                       descricao: "\(linhas.count) na sala",
                       aviso: maos > 0 ? maos : nil, atencao: maos > 0)
                cartao(.arquivos, icone: "attach_file", titulo: "Arquivos",
                       descricao: "Compartilhe e receba arquivos",
                       aviso: viewModel.arquivosRecebidos.isEmpty ? nil : viewModel.arquivosRecebidos.count, atencao: false)
                cartao(.enquete, icone: "bar_chart", titulo: "Enquetes",
                       descricao: abertas.isEmpty ? "Pergunte e veja as respostas" : abertas.count == 1 ? "1 enquete aberta" : "\(abertas.count) enquetes abertas",
                       aviso: abertas.isEmpty ? nil : abertas.count, atencao: false)
                cartao(.jogo, icone: "gamepad", titulo: "Jogos",
                       descricao: !viewModel.jogo.habilitado ? "Desligado" : viewModel.jogo.resumo.jogando > 0 ? "Ligado · \(viewModel.jogo.resumo.jogando) jogando" : "Ligado",
                       aviso: viewModel.jogo.habilitado && viewModel.jogo.resumo.jogando > 0 ? viewModel.jogo.resumo.jogando : nil, atencao: false)
                cartao(.configuracoes, icone: "tune", titulo: "Configurações",
                       descricao: "Recebimento de arquivos",
                       aviso: nil, atencao: false)
            }
            .padding(.horizontal, 16)
            .padding(.bottom, 16)
        }
    }

    private func cartao(_ destino: AbaDoPainel, icone: String, titulo: String, descricao: String, aviso: Int?, atencao: Bool) -> some View {
        Button { abrir(destino) } label: {
            HStack(spacing: 14) {
                ZStack {
                    RoundedRectangle(cornerRadius: M3.Canto.medio, style: .continuous).fill(M3.secondaryContainer)
                    M3Icone(nome: icone, tamanho: 22).foregroundColor(M3.onSecondaryContainer)
                }
                .frame(width: 40, height: 40)
                VStack(alignment: .leading, spacing: 2) {
                    Text(titulo).m3(.titleSmall).foregroundColor(M3.onSurface)
                    Text(descricao).m3(.bodySmall).foregroundColor(M3.onSurfaceVariant).lineLimit(1)
                }
                Spacer(minLength: 0)
                if let aviso {
                    Text("\(aviso)")
                        .font(M3Tipo.fonte(tamanho: 12, peso: 500))
                        .foregroundColor(atencao ? M3.onAtencaoForte : M3.onPrimary)
                        .frame(minWidth: 20, minHeight: 20).padding(.horizontal, 4)
                        .background(Capsule().fill(atencao ? M3.atencaoForte : M3.primary))
                }
                M3Icone(nome: "chevron_right", tamanho: 22).foregroundColor(M3.onSurfaceVariant)
            }
            .padding(.horizontal, 14).padding(.vertical, 12)
            .frame(maxWidth: .infinity, alignment: .leading)
            .m3Superficie(M3.surfaceContainer, canto: 20)
            .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
        .accessibilityLabel("\(titulo). \(descricao)")
    }
}
