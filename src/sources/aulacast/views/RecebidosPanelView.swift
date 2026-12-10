import SwiftUI

/// "Dos participantes" (ADR-013): o que os participantes enviaram ao anfitrião, no desenho aprovado:
/// cartões com Abrir e Salvar em…, "Recebendo…" com progresso, e o rodapé com o limite e "Salvar todos em…".
struct RecebidosPanelView: View {
    @ObservedObject var viewModel: MainViewModel

    var body: some View {
        VStack(spacing: 0) {
            if let recado = viewModel.recadoDosRecebidos {
                Text(recado).m3(.bodySmall).foregroundColor(M3.onErrorContainer)
                    .padding(12).frame(maxWidth: .infinity, alignment: .leading)
                    .m3Superficie(M3.errorContainer, canto: M3.Canto.medio)
                    .padding(.horizontal, 16).padding(.bottom, 8)
            }
            if viewModel.arquivosRecebidos.isEmpty && viewModel.enviosEmAndamento.isEmpty {
                vazio
            } else {
                ScrollView {
                    VStack(spacing: 10) {
                        ForEach(viewModel.enviosEmAndamento) { andamento($0) }
                        ForEach(viewModel.arquivosRecebidos) { cartao($0) }
                    }
                    .padding(.horizontal, 16)
                }
            }
            rodape
        }
    }

    private var vazio: some View {
        VStack(spacing: 10) {
            M3Icone(nome: "download", tamanho: 40).foregroundColor(M3.onSurfaceVariant)
            Text(viewModel.recebimentoLigado ? "Nenhum arquivo recebido" : "Recebimento desligado")
                .m3(.titleMedium).foregroundColor(M3.onSurface)
            Text(viewModel.recebimentoLigado ? "O que os participantes enviarem aparece aqui" : "Ligue em Ferramentas, Configurações, para os participantes enviarem")
                .m3(.bodyMedium).foregroundColor(M3.onSurfaceVariant)
                .multilineTextAlignment(.center).frame(maxWidth: 260)
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity)
    }

    private var rodape: some View {
        VStack(alignment: .leading, spacing: 10) {
            Divider()
            M3Botao(titulo: "Salvar todos em…", variante: .preenchido, altura: 44, larguraMinima: 300) { viewModel.salvarTodosOsRecebidos() }
                .frame(maxWidth: .infinity)
                .disabled(viewModel.arquivosRecebidos.isEmpty)
        }
        .padding(.horizontal, 16)
        .padding(.top, 12)
        .padding(.bottom, 16)
    }

    // MARK: Cartões

    private func miniatura() -> some View {
        ZStack {
            RoundedRectangle(cornerRadius: M3.Canto.medio, style: .continuous).fill(M3.secondaryContainer)
            M3Icone(nome: "description", tamanho: 22).foregroundColor(M3.onSecondaryContainer)
        }
        .frame(width: 40, height: 40)
    }

    private func tamanho(_ bytes: Int64) -> String { ByteCountFormatter.string(fromByteCount: bytes, countStyle: .file) }

    private func cartao(_ a: ArquivoRecebido) -> some View {
        VStack(alignment: .leading, spacing: 10) {
            HStack(spacing: 12) {
                miniatura()
                VStack(alignment: .leading, spacing: 2) {
                    Text(a.nome).m3(.bodyLarge).foregroundColor(M3.onSurface).lineLimit(1).truncationMode(.middle).help(a.nome)
                    Text("\(a.de) · \(tamanho(a.tamanho)) · \(a.recebidoEm.formatted(date: .omitted, time: .shortened))")
                        .m3(.bodySmall).foregroundColor(M3.onSurfaceVariant).lineLimit(1)
                }
                Spacer(minLength: 0)
            }
            HStack(spacing: 8) {
                M3Botao(titulo: "Abrir", variante: .tonal, altura: 36) { viewModel.abrirRecebido(a) }
                M3Botao(titulo: "Salvar em…", variante: .contorno, altura: 36) { viewModel.salvarRecebido(a) }
            }
        }
        .padding(.horizontal, 16).padding(.vertical, 14)
        .frame(maxWidth: .infinity, alignment: .leading)
        .m3Superficie(M3.surfaceContainerHigh, canto: 20)
    }

    private func andamento(_ e: EnvioEmAndamento) -> some View {
        VStack(alignment: .leading, spacing: 10) {
            HStack(spacing: 12) {
                miniatura()
                VStack(alignment: .leading, spacing: 2) {
                    Text(e.nome).m3(.bodyLarge).foregroundColor(M3.onSurface).lineLimit(1).truncationMode(.middle)
                    Text("\(e.de) · \(tamanho(e.tamanho))").m3(.bodySmall).foregroundColor(M3.onSurfaceVariant).lineLimit(1)
                }
                Spacer(minLength: 0)
            }
            VStack(spacing: 6) {
                HStack {
                    Text("Recebendo…")
                    Spacer()
                    Text("\(Int(e.fracao * 100))%")
                }
                .m3(.bodySmall).foregroundColor(M3.onSurfaceVariant)
                ProgressView(value: e.fracao).tint(M3.primary)
            }
        }
        .padding(.horizontal, 16).padding(.vertical, 14)
        .frame(maxWidth: .infinity, alignment: .leading)
        .m3Superficie(M3.surfaceContainerHigh, canto: 20)
    }
}

/// Configurações avançadas do recebimento (desenho "Ajustes"), agora no painel "Configurações" de
/// Ferramentas: liga/desliga e o tamanho máximo por arquivo.
struct ConfiguracoesDeRecebimentoView: View {
    @ObservedObject var viewModel: MainViewModel
    @Environment(\.accessibilityReduceMotion) private var reduzirMovimento

    var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 20) {
                // Dois assuntos, dois blocos: ligar o recebimento e o tamanho máximo de cada arquivo.
                bloco("Recebimento de arquivos") {
                    M3LinhaDeAlternancia(titulo: "Receber arquivos dos participantes", icone: "description", ligado: $viewModel.recebimentoLigado)
                        .padding(.horizontal, -8)
                }
                // O tamanho só faz sentido com o recebimento ligado: desligado, o bloco some.
                if viewModel.recebimentoLigado {
                bloco("Tamanho máximo por arquivo") {
                    LazyVGrid(columns: [GridItem(.adaptive(minimum: 76), spacing: 8)], alignment: .leading, spacing: 8) {
                        ForEach(UploadReceiverService.limitesPermitidos, id: \.self) { limite in
                            let ativo = viewModel.limiteDeRecebimento == limite
                            Button { viewModel.limiteDeRecebimento = limite } label: {
                                Text(UploadReceiverService.formatar(limite))
                                    .font(M3Tipo.fonte(tamanho: 14, peso: ativo ? 500 : 400))
                                    .foregroundColor(ativo ? M3.onSecondaryContainer : M3.onSurface)
                                    .lineLimit(1)
                                    .frame(maxWidth: .infinity)
                                    .frame(height: 36)
                                    .background(Capsule().fill(ativo ? M3.secondaryContainer : Color.clear))
                                    .overlay(Capsule().stroke(M3.outline, lineWidth: ativo ? 0 : 1.5))
                            }
                            .buttonStyle(.plain)
                        }
                    }
                    .padding(.vertical, 12)
                }
                .transition(.opacity)
                }
            }
            .padding(.horizontal, 16)
            .padding(.bottom, 16)
            .animation(reduzirMovimento ? nil : M3.Mola.padrao, value: viewModel.recebimentoLigado)
        }
    }

    /// Um bloco com título e um cartão tonal, como as seções de ajustes do Meet.
    private func bloco<Conteudo: View>(_ titulo: String, @ViewBuilder _ conteudo: () -> Conteudo) -> some View {
        VStack(alignment: .leading, spacing: 8) {
            Text(titulo).m3(.labelLarge).foregroundColor(M3.onSurfaceVariant).padding(.horizontal, 4)
            VStack(alignment: .leading, spacing: 0) { conteudo() }
                .padding(.horizontal, 12).padding(.vertical, 4)
                .frame(maxWidth: .infinity, alignment: .leading)
                .m3Superficie(M3.surfaceContainer, canto: 20)
        }
    }
}
