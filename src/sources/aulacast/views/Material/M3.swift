import SwiftUI
import AppKit
import CoreText

// Material 3 (Expressive) para o app do professor, em SwiftUI.
//
// Não há biblioteca oficial de Material para o Mac: a Material Components for iOS está
// em manutenção desde 2021 e só roda em iOS/UIKit. Por isso os tokens (cor, tipo, forma,
// movimento) estão aqui, com os valores do Material 3, e o que vem de biblioteca oficial
// são as fontes: Google Sans Flex (OFL) e Material Symbols Rounded (Apache 2.0),
// recortadas só para o que o app usa, em src/web-assets/fonts.

// MARK: - Fontes

enum M3Fontes {
    static let familiaDeTexto = "Google Sans Flex"
    static let familiaDeIcones = "Material Symbols Rounded"

    /// Registra as fontes do app uma única vez, na primeira vez que alguém pedir uma.
    private static let registro: Bool = {
        guard let pasta = pastaDasFontes() else { return false }
        let arquivos = (try? FileManager.default.contentsOfDirectory(at: pasta, includingPropertiesForKeys: nil)) ?? []
        var algum = false
        for arquivo in arquivos where arquivo.pathExtension.lowercased() == "ttf" {
            if CTFontManagerRegisterFontsForURL(arquivo as CFURL, .process, nil) { algum = true }
        }
        return algum
    }()

    /// As fontes moram na pasta do site (`web-assets/fonts`): a página do aluno usa as
    /// mesmas, então há uma cópia só, achada pela mesma busca que acha o site.
    static func pastaDasFontes() -> URL? {
        let pasta = WebAssetsPathResolver.resolve().appendingPathComponent("fonts")
        var ehPasta: ObjCBool = false
        return FileManager.default.fileExists(atPath: pasta.path, isDirectory: &ehPasta) && ehPasta.boolValue ? pasta : nil
    }

    private static var cache: [String: NSFont] = [:]

    /// Fonte variável com os eixos pedidos (peso, tamanho óptico, preenchimento).
    static func fonte(_ familia: String, tamanho: CGFloat, eixos: [String: CGFloat]) -> NSFont? {
        _ = registro
        let chave = "\(familia)|\(tamanho)|\(eixos.sorted { $0.key < $1.key })"
        if let pronta = cache[chave] { return pronta }
        var variacoes: [NSNumber: CGFloat] = [:]
        for (tag, valor) in eixos { variacoes[NSNumber(value: codigoDoEixo(tag))] = valor }
        let descritor = NSFontDescriptor(fontAttributes: [
            .family: familia,
            NSFontDescriptor.AttributeName(rawValue: kCTFontVariationAttribute as String): variacoes
        ])
        guard let fonte = NSFont(descriptor: descritor, size: tamanho), fonte.familyName == familia else { return nil }
        cache[chave] = fonte
        return fonte
    }

    private static func codigoDoEixo(_ tag: String) -> UInt32 {
        tag.unicodeScalars.reduce(0) { ($0 << 8) | $1.value }
    }
}

// MARK: - Cores (esquema do Google em Material 3, claro e escuro)

enum M3 {
    static let primary = Color.dynamic(light: 0x0B57D0, dark: 0xA8C7FA)
    static let onPrimary = Color.dynamic(light: 0xFFFFFF, dark: 0x062E6F)
    static let primaryContainer = Color.dynamic(light: 0xD3E3FD, dark: 0x0842A0)
    static let onPrimaryContainer = Color.dynamic(light: 0x041E49, dark: 0xD3E3FD)
    static let secondaryContainer = Color.dynamic(light: 0xC2E7FF, dark: 0x004A77)
    static let onSecondaryContainer = Color.dynamic(light: 0x001D35, dark: 0xC2E7FF)
    static let tertiary = Color.dynamic(light: 0x146C2E, dark: 0x6DD58C)
    static let tertiaryContainer = Color.dynamic(light: 0xC4EED0, dark: 0x0F5223)
    static let onTertiaryContainer = Color.dynamic(light: 0x072711, dark: 0xC4EED0)
    static let error = Color.dynamic(light: 0xB3261E, dark: 0xF2B8B5)
    static let onError = Color.dynamic(light: 0xFFFFFF, dark: 0x601410)
    static let errorContainer = Color.dynamic(light: 0xF9DEDC, dark: 0x8C1D18)
    static let onErrorContainer = Color.dynamic(light: 0x410E0B, dark: 0xF9DEDC)
    /// Vermelho do "encerrar" (como o botão de sair da chamada do Meet), igual nos dois modos.
    static let danger = Color(hex: 0xDC362E)
    static let onDanger = Color.white
    static let warningContainer = Color.dynamic(light: 0xFFDF99, dark: 0x5C4300)
    static let onWarningContainer = Color.dynamic(light: 0x261A00, dark: 0xFFDF99)
    /// Atenção (mão levantada): a mesma paleta âmbar do `warningContainer`, em tom de
    /// conteúdo (40 no claro, 80 no escuro) para ícone sobre a superfície. O vermelho fica
    /// reservado para o que é erro ou não lido; mão levantada é pedido, não problema.
    static let atencao = Color.dynamic(light: 0x7C5800, dark: 0xF8BD2A)
    /// Âmbar saturado para o contador, igual nos dois modos (como o `danger`): num selo de
    /// 18 pt o tom de contêiner some, e o professor precisa notar a mão de relance.
    static let atencaoForte = Color(hex: 0xFBBC04)
    static let onAtencaoForte = Color(hex: 0x261A00)

    static let surface = Color.dynamic(light: 0xFFFFFF, dark: 0x131314)
    static let surfaceContainerLowest = Color.dynamic(light: 0xFFFFFF, dark: 0x0E0E0E)
    static let surfaceContainerLow = Color.dynamic(light: 0xF8FAFD, dark: 0x1B1B1B)
    static let surfaceContainer = Color.dynamic(light: 0xF0F4F9, dark: 0x1E1F20)
    static let surfaceContainerHigh = Color.dynamic(light: 0xE9EEF6, dark: 0x282A2C)
    static let surfaceContainerHighest = Color.dynamic(light: 0xDDE3EA, dark: 0x333537)
    static let onSurface = Color.dynamic(light: 0x1F1F1F, dark: 0xE3E3E3)
    /// Snackbar: escuro no tema claro e claro no escuro.
    static let inverseSurface = Color.dynamic(light: 0x303030, dark: 0xE3E3E3)
    static let inverseOnSurface = Color.dynamic(light: 0xF2F2F2, dark: 0x303030)
    static let onSurfaceVariant = Color.dynamic(light: 0x444746, dark: 0xC4C7C5)
    static let outline = Color.dynamic(light: 0x747775, dark: 0x8E918F)
    static let outlineVariant = Color.dynamic(light: 0xC4C7C5, dark: 0x444746)

    // MARK: Formas (cantos do Material 3)
    enum Canto {
        static let extraPequeno: CGFloat = 4
        static let pequeno: CGFloat = 8
        static let medio: CGFloat = 12
        static let grande: CGFloat = 16
        static let extraGrande: CGFloat = 28
    }

    // MARK: Movimento (molas do M3 Expressive: rigidez 1400/700/300, amortecimento 0,9)
    enum Mola {
        static let rapida = Animation.spring(response: 0.17, dampingFraction: 0.9)
        static let padrao = Animation.spring(response: 0.24, dampingFraction: 0.9)
        static let lenta = Animation.spring(response: 0.36, dampingFraction: 0.9)
        /// Para cor e opacidade: sem ultrapassar o alvo.
        static let efeito = Animation.spring(response: 0.24, dampingFraction: 1)
    }
}

// MARK: - Tipografia (escala do Material 3 em Google Sans Flex)

enum M3Tipo {
    case displaySmall, headlineSmall, titleLarge, titleMedium, titleSmall
    case bodyLarge, bodyMedium, bodySmall, labelLarge, labelMedium, labelSmall

    var tamanho: CGFloat {
        switch self {
        case .displaySmall: return 36
        case .headlineSmall: return 24
        case .titleLarge: return 22
        case .titleMedium: return 16
        case .titleSmall: return 14
        case .bodyLarge: return 16
        case .bodyMedium: return 14
        case .bodySmall: return 12
        case .labelLarge: return 14
        case .labelMedium: return 12
        case .labelSmall: return 11
        }
    }

    var peso: CGFloat {
        switch self {
        case .titleMedium, .titleSmall, .labelLarge, .labelMedium, .labelSmall: return 500
        default: return 400
        }
    }

    var fonte: Font {
        M3Tipo.fonte(tamanho: tamanho, peso: peso)
    }

    static func fonte(tamanho: CGFloat, peso: CGFloat) -> Font {
        if let nsFont = M3Fontes.fonte(M3Fontes.familiaDeTexto, tamanho: tamanho,
                                       eixos: ["wght": peso, "opsz": tamanho]) {
            return Font(nsFont)
        }
        let equivalente: Font.Weight = peso >= 600 ? .semibold : peso >= 500 ? .medium : .regular
        return .system(size: tamanho, weight: equivalente)
    }
}

extension View {
    func m3(_ tipo: M3Tipo) -> some View { font(tipo.fonte) }
}

// MARK: - Ícones (Material Symbols Rounded)

struct M3Icone: View {
    let nome: String
    var tamanho: CGFloat = 24
    /// Preenchido marca estado ativo, como os ícones do Meet.
    var preenchido = false
    var peso: CGFloat = 400

    static let codigos: [String: UInt32] = [
        "add": 0xE145,
        "arrow_forward": 0xE5C8,
        "attach_file": 0xE226,
        "back_hand": 0xE764,
        "cancel": 0xE888,
        "cast": 0xE307,
        "cast_for_education": 0xEFEC,
        "chat": 0xE0C9,
        "check": 0xE668,
        "check_circle": 0xF0BE,
        "chevron_right": 0xE5CC,
        "circle": 0xEF4A,
        "close": 0xE5CD,
        "expand_more": 0xE5CF,
        "cloud_off": 0xE2C1,
        "co_present": 0xEAF0,
        "content_copy": 0xE14D,
        "description": 0xE873,
        "desktop_windows": 0xE30C,
        "download": 0xF090,
        "draft": 0xE66D,
        "error": 0xF8B6,
        "file_present": 0xEA0E,
        "folder": 0xE2C7,
        "forum": 0xE8AF,
        "fullscreen": 0xE5D0,
        "fullscreen_exit": 0xE5D1,
        "group": 0xEA21,
        "info": 0xE88E,
        "ios_share": 0xE6B8,
        "keep": 0xF027,
        "keep_off": 0xE6F9,
        "keyboard_arrow_down": 0xE313,
        "lan": 0xEB2F,
        "link": 0xE250,
        "logout": 0xE9BA,
        "mark_chat_unread": 0xF189,
        "more_vert": 0xE5D4,
        "open_in_new": 0xE89E,
        "pause": 0xE034,
        "pause_circle": 0xE1A2,
        "person": 0xF0D3,
        "play_arrow": 0xE037,
        "play_circle": 0xE1C4,
        "present_to_all": 0xE0DF,
        "push_pin": 0xF10D,
        "radio_button_checked": 0xE837,
        "refresh": 0xE5D5,
        "schedule": 0xEFD6,
        "screen_share": 0xE0E2,
        "send": 0xE163,
        "sensors": 0xE51E,
        "slideshow": 0xE41B,
        "stop": 0xE047,
        "stop_circle": 0xEF71,
        "sync": 0xE627,
        "tune": 0xE429,
        "upload_file": 0xE9FC,
        "visibility": 0xE8F4,
        "visibility_off": 0xE8F5,
        "warning": 0xF083,
        "web_asset": 0xE069,
        "wifi": 0xE63E,
        "wifi_off": 0xE648,
    ]

    /// Ícones que não estão na fonte reduzida do app e são desenhados como forma (herdam cor e tamanho).
    static let desenhados: Set<String> = ["bar_chart", "gamepad", "apps", "upload", "carta", "chevron_left", "remove"]

    @ViewBuilder
    var body: some View {
        if nome == "bar_chart" {
            GraficoDeBarras()
                .frame(width: tamanho, height: tamanho)
                .accessibilityHidden(true)
        } else if nome == "apps" {
            GradeDeApps()
                .frame(width: tamanho, height: tamanho)
                .accessibilityHidden(true)
        } else if nome == "carta" {
            CartaDeEspadas()
                .frame(width: tamanho, height: tamanho)
                .accessibilityHidden(true)
        } else if nome == "chevron_left" || nome == "remove" {
            TracoSimples(menos: nome == "remove")
                .frame(width: tamanho, height: tamanho)
                .accessibilityHidden(true)
        } else if nome == "upload" {
            EnviarParaCima()
                .frame(width: tamanho, height: tamanho)
                .accessibilityHidden(true)
        } else if nome == "gamepad" {
            ControleDeJogo()
                .frame(width: tamanho, height: tamanho)
                .accessibilityHidden(true)
        } else {
            Text(String(Character(UnicodeScalar(Self.codigos[nome] ?? 0xE88E) ?? "?")))
                .font(fonte)
                .frame(width: tamanho, height: tamanho)
                .accessibilityHidden(true)
        }
    }

    private var fonte: Font {
        if let nsFont = M3Fontes.fonte(M3Fontes.familiaDeIcones, tamanho: tamanho,
                                       eixos: ["FILL": preenchido ? 1 : 0, "wght": peso, "opsz": min(48, max(20, tamanho))]) {
            return Font(nsFont)
        }
        return .system(size: tamanho * 0.8)
    }
}

/// Gráfico de barras do Material (`bar_chart`), três barras de cantos arredondados numa grade de 24.
struct GraficoDeBarras: Shape {
    func path(in rect: CGRect) -> Path {
        let u = min(rect.width, rect.height) / 24
        let barras: [(x: CGFloat, topo: CGFloat)] = [(4, 12), (10, 4), (16, 9)]
        var p = Path()
        for b in barras {
            p.addRoundedRect(in: CGRect(x: rect.minX + b.x * u, y: rect.minY + b.topo * u, width: 4 * u, height: (20 - b.topo) * u),
                             cornerSize: CGSize(width: 1.5 * u, height: 1.5 * u))
        }
        return p
    }
}

/// Carta de baralho com um naipe de espadas (o Vinte-e-um), numa grade de 24. Herda cor e tamanho.
struct CartaDeEspadas: Shape {
    func path(in rect: CGRect) -> Path {
        let u = min(rect.width, rect.height) / 24
        func pt(_ x: CGFloat, _ y: CGFloat) -> CGPoint { CGPoint(x: rect.minX + x * u, y: rect.minY + y * u) }
        let contorno = Path(roundedRect: CGRect(x: rect.minX + 4.5 * u, y: rect.minY + 2.5 * u, width: 15 * u, height: 19 * u),
                            cornerSize: CGSize(width: 2.6 * u, height: 2.6 * u))
            .strokedPath(StrokeStyle(lineWidth: 1.7 * u, lineCap: .round, lineJoin: .round))
        // Espadas: topo em (12, 8.2), 8,5 de altura e 7,6 de largura.
        let cx: CGFloat = 12, t: CGFloat = 8.2, h: CGFloat = 8.5, w: CGFloat = 7.6
        var naipe = Path()
        naipe.move(to: pt(cx, t))
        naipe.addCurve(to: pt(cx - w / 2, t + h * 0.62), control1: pt(cx - w * 0.12, t + h * 0.18), control2: pt(cx - w / 2, t + h * 0.36))
        naipe.addCurve(to: pt(cx - w * 0.04, t + h * 0.74), control1: pt(cx - w / 2, t + h * 0.95), control2: pt(cx - w * 0.2, t + h * 0.9))
        naipe.addLine(to: pt(cx - w * 0.22, t + h))
        naipe.addLine(to: pt(cx + w * 0.22, t + h))
        naipe.addLine(to: pt(cx + w * 0.04, t + h * 0.74))
        naipe.addCurve(to: pt(cx + w / 2, t + h * 0.62), control1: pt(cx + w * 0.2, t + h * 0.9), control2: pt(cx + w / 2, t + h * 0.95))
        naipe.addCurve(to: pt(cx, t), control1: pt(cx + w / 2, t + h * 0.36), control2: pt(cx + w * 0.12, t + h * 0.18))
        naipe.closeSubpath()
        var p = contorno
        p.addPath(naipe)
        return p
    }
}

/// `chevron_left` e `remove` do Material, que faltam na fonte reduzida: traço de 2 numa grade de 24.
struct TracoSimples: Shape {
    var menos = false
    func path(in rect: CGRect) -> Path {
        let u = min(rect.width, rect.height) / 24
        func pt(_ x: CGFloat, _ y: CGFloat) -> CGPoint { CGPoint(x: rect.minX + x * u, y: rect.minY + y * u) }
        var p = Path()
        if menos {
            p.move(to: pt(6, 12)); p.addLine(to: pt(18, 12))
        } else {
            p.move(to: pt(14.5, 6.5)); p.addLine(to: pt(9, 12)); p.addLine(to: pt(14.5, 17.5))
        }
        return p.strokedPath(StrokeStyle(lineWidth: 2 * u, lineCap: .round, lineJoin: .round))
    }
}

/// `upload` do Material: o par do `download` (a mesma bandeja), com a seta apontando para cima.
/// Traço de 2 numa grade de 24, pontas arredondadas; herda cor e tamanho.
struct EnviarParaCima: Shape {
    func path(in rect: CGRect) -> Path {
        let u = min(rect.width, rect.height) / 24
        func ponto(_ x: CGFloat, _ y: CGFloat) -> CGPoint { CGPoint(x: rect.minX + x * u, y: rect.minY + y * u) }
        var p = Path()
        // Seta: haste e ponta.
        p.move(to: ponto(12, 16)); p.addLine(to: ponto(12, 4))
        p.move(to: ponto(7, 9)); p.addLine(to: ponto(12, 4)); p.addLine(to: ponto(17, 9))
        // Bandeja: um "U" de cantos arredondados embaixo.
        p.move(to: ponto(5, 15))
        p.addLine(to: ponto(5, 18))
        p.addQuadCurve(to: ponto(7, 20), control: ponto(5, 20))
        p.addLine(to: ponto(17, 20))
        p.addQuadCurve(to: ponto(19, 18), control: ponto(19, 20))
        p.addLine(to: ponto(19, 15))
        return p.strokedPath(StrokeStyle(lineWidth: 2 * u, lineCap: .round, lineJoin: .round))
    }
}

/// Grade 3×3 de pontos (`apps` do Material): o botão "Ferramentas". Herda cor e tamanho.
struct GradeDeApps: Shape {
    func path(in rect: CGRect) -> Path {
        let u = min(rect.width, rect.height) / 24
        var p = Path()
        for linha in 0..<3 {
            for coluna in 0..<3 {
                let cx = (5 + CGFloat(coluna) * 7) * u, cy = (5 + CGFloat(linha) * 7) * u
                p.addEllipse(in: CGRect(x: rect.minX + cx - 2 * u, y: rect.minY + cy - 2 * u, width: 4 * u, height: 4 * u))
            }
        }
        return p
    }
}

/// Controle de videogame em contorno (o jogo da sala de espera), numa grade de 24. Herda cor e tamanho.
struct ControleDeJogo: Shape {
    func path(in rect: CGRect) -> Path {
        let u = min(rect.width, rect.height) / 24
        func P(_ x: CGFloat, _ y: CGFloat) -> CGPoint { CGPoint(x: rect.minX + x * u, y: rect.minY + y * u) }
        var corpo = Path()
        corpo.move(to: P(7.5, 7))
        corpo.addLine(to: P(16.5, 7))
        corpo.addCurve(to: P(21.6, 12), control1: P(19, 7), control2: P(21, 9))
        corpo.addCurve(to: P(20, 17.5), control1: P(22, 14.5), control2: P(22, 16.5))
        corpo.addCurve(to: P(16.8, 15.8), control1: P(18.5, 18.2), control2: P(17.5, 16.8))
        corpo.addCurve(to: P(15.4, 15), control1: P(16.4, 15.2), control2: P(16, 15))
        corpo.addLine(to: P(8.6, 15))
        corpo.addCurve(to: P(7.2, 15.8), control1: P(8, 15), control2: P(7.6, 15.2))
        corpo.addCurve(to: P(4, 17.5), control1: P(6.5, 16.8), control2: P(5.5, 18.2))
        corpo.addCurve(to: P(2.4, 12), control1: P(2, 16.5), control2: P(2, 14.5))
        corpo.addCurve(to: P(7.5, 7), control1: P(3, 9), control2: P(5, 7))
        corpo.closeSubpath()
        var p = corpo.strokedPath(StrokeStyle(lineWidth: 1.6 * u, lineCap: .round, lineJoin: .round))
        // Cruz à esquerda e dois botões à direita.
        var cruz = Path()
        cruz.addRect(CGRect(x: rect.minX + 6.7 * u, y: rect.minY + 8.7 * u, width: 1.6 * u, height: 4.6 * u))
        cruz.addRect(CGRect(x: rect.minX + 5.2 * u, y: rect.minY + 10.2 * u, width: 4.6 * u, height: 1.6 * u))
        // As barras se sobrepõem no centro: une-as num contorno só para o preenchimento não furar.
        p.addPath(cruz)
        p.addEllipse(in: CGRect(x: rect.minX + 14.9 * u, y: rect.minY + 9.1 * u, width: 2.2 * u, height: 2.2 * u))
        p.addEllipse(in: CGRect(x: rect.minX + 16.9 * u, y: rect.minY + 11.1 * u, width: 2.2 * u, height: 2.2 * u))
        return p
    }
}

// MARK: - Camada de estado (hover e clique)

/// Véu de 8% no hover e 10% no clique, da cor do conteúdo — a "state layer" do Material.
struct M3CamadaDeEstado: ViewModifier {
    let cor: Color
    let formato: AnyShape
    let pressionado: Bool
    @State private var sobre = false

    func body(content: Content) -> some View {
        content
            .overlay(formato.fill(cor.opacity(pressionado ? 0.10 : sobre ? 0.08 : 0)))
            .onHover { sobre = $0 }
            .animation(M3.Mola.efeito, value: sobre)
            .animation(M3.Mola.efeito, value: pressionado)
    }
}

// MARK: - Botão de ícone

/// `atencao` é o contêiner âmbar, para o que pede a vez do professor (a mão levantada).
enum M3VarianteDoIcone { case padrao, tonal, preenchido, perigo, atencao }

/// Botão de ícone do M3 Expressive: redondo; quando selecionado, fica preenchido e ganha
/// cantos menores (o "shape morph" dos botões de alternância).
struct M3BotaoDeIcone: View {
    let icone: String
    var variante: M3VarianteDoIcone = .tonal
    var tamanho: CGFloat = 48
    var selecionado = false
    var contador: Int? = nil
    var contadorNeutro = false
    /// Contador em âmbar: conta quem está esperando o professor (mãos levantadas).
    var contadorDeAtencao = false
    /// Ícone preenchido mesmo sem estar selecionado: a mão levantada é um estado do aluno,
    /// não do botão, e no Meet ela aparece sempre cheia.
    var iconePreenchido = false
    var ajuda: String = ""
    let acao: () -> Void

    var body: some View {
        Button(action: acao) {
            M3Icone(nome: icone, tamanho: tamanho * 0.46, preenchido: selecionado || iconePreenchido)
        }
        .buttonStyle(Estilo(variante: variante, tamanho: tamanho, selecionado: selecionado))
        .overlay(alignment: .topTrailing) {
            if let contador, contador > 0 {
                M3Contador(valor: contador, neutro: contadorNeutro, atencao: contadorDeAtencao)
                    .offset(x: 4, y: -2)
                    .transition(.scale.combined(with: .opacity))
            }
        }
        .animation(M3.Mola.rapida, value: contador ?? 0)
        .help(ajuda)
        .accessibilityLabel(ajuda)
    }

    struct Estilo: ButtonStyle {
        let variante: M3VarianteDoIcone
        let tamanho: CGFloat
        let selecionado: Bool
        @Environment(\.isEnabled) private var ativo

        func makeBody(configuration: Configuration) -> some View {
            let (fundo, frente) = cores
            let raio = selecionado ? tamanho * 0.3 : tamanho / 2
            let forma = RoundedRectangle(cornerRadius: raio, style: .continuous)
            return configuration.label
                .foregroundColor(frente)
                .frame(width: tamanho, height: tamanho)
                .background(forma.fill(fundo))
                .modifier(M3CamadaDeEstado(cor: frente, formato: AnyShape(forma), pressionado: configuration.isPressed))
                .contentShape(forma)
                .scaleEffect(configuration.isPressed ? 0.94 : 1)
                .opacity(ativo ? 1 : 0.38)
                .animation(M3.Mola.rapida, value: configuration.isPressed)
                .animation(M3.Mola.padrao, value: selecionado)
        }

        private var cores: (Color, Color) {
            if selecionado { return (M3.primary, M3.onPrimary) }
            switch variante {
            case .padrao: return (.clear, M3.onSurfaceVariant)
            case .tonal: return (M3.surfaceContainerHighest, M3.onSurface)
            case .preenchido: return (M3.primary, M3.onPrimary)
            case .perigo: return (M3.danger, M3.onDanger)
            case .atencao: return (M3.warningContainer, M3.onWarningContainer)
            }
        }
    }
}

// MARK: - Botão comum (pílula)

enum M3VarianteDoBotao { case preenchido, tonal, texto, perigo, contorno }

struct M3Botao: View {
    let titulo: String
    var icone: String? = nil
    var variante: M3VarianteDoBotao = .preenchido
    var altura: CGFloat = 40
    var larguraMinima: CGFloat = 0
    let acao: () -> Void

    var body: some View {
        Button(action: acao) {
            HStack(spacing: 8) {
                if let icone { M3Icone(nome: icone, tamanho: altura >= 48 ? 22 : 18, preenchido: true) }
                Text(titulo).font(M3Tipo.fonte(tamanho: altura >= 48 ? 16 : 14, peso: 500))
            }
            .padding(.horizontal, altura >= 48 ? 24 : 16)
            .frame(minWidth: larguraMinima)
            .frame(height: altura)
        }
        .buttonStyle(Estilo(variante: variante))
    }

    struct Estilo: ButtonStyle {
        let variante: M3VarianteDoBotao
        @Environment(\.isEnabled) private var ativo

        func makeBody(configuration: Configuration) -> some View {
            let (fundo, frente, borda) = cores
            let forma = Capsule(style: .continuous)
            return configuration.label
                .foregroundColor(frente)
                .background(forma.fill(fundo))
                .overlay(forma.stroke(borda, lineWidth: borda == .clear ? 0 : 1))
                .modifier(M3CamadaDeEstado(cor: frente, formato: AnyShape(forma), pressionado: configuration.isPressed))
                .contentShape(forma)
                .scaleEffect(configuration.isPressed ? 0.97 : 1)
                .opacity(ativo ? 1 : 0.38)
                .animation(M3.Mola.rapida, value: configuration.isPressed)
        }

        private var cores: (Color, Color, Color) {
            switch variante {
            case .preenchido: return (M3.primary, M3.onPrimary, .clear)
            case .tonal: return (M3.secondaryContainer, M3.onSecondaryContainer, .clear)
            case .texto: return (.clear, M3.primary, .clear)
            case .perigo: return (M3.danger, M3.onDanger, .clear)
            case .contorno: return (.clear, M3.primary, M3.outlineVariant)
            }
        }
    }
}

// MARK: - Linha de alternância

/// Item de lista do M3 com um interruptor à direita: título, legenda e o `Toggle`, mas a
/// linha inteira é a área de toque — tocar em qualquer parte liga ou desliga, não só o
/// interruptor. É a recomendação do próprio M3 para itens de lista com controle de
/// alternância (m3.material.io/components/lists): o alvo mínimo de toque de 48dp vale
/// para a linha toda, e é assim que o Android trata as próprias telas de Ajustes.
///
/// O `Toggle` continua aí só para o desenho (a "pílula" indo de um lado a outro é dele);
/// quem responde ao toque é o `Button` que envolve a linha — daí o `allowsHitTesting(false)`
/// nele, senão um toque bem em cima do interruptor alternaria duas vezes (a do `Button` e a
/// do próprio `Toggle`) e voltaria ao estado de antes.
struct M3LinhaDeAlternancia: View {
    let titulo: String
    /// Sem legenda a linha mostra só o título (interruptores das enquetes).
    var legenda: String? = nil
    /// Ícone opcional antes do título.
    var icone: String? = nil
    @Binding var ligado: Bool

    var body: some View {
        Button {
            ligado.toggle()
        } label: {
            HStack(spacing: 12) {
                if let icone {
                    M3Icone(nome: icone, tamanho: 24).foregroundColor(M3.onSurfaceVariant)
                }
                VStack(alignment: .leading, spacing: 2) {
                    Text(titulo)
                        .m3(.titleSmall)
                        .foregroundColor(M3.onSurface)
                    if let legenda {
                        Text(legenda)
                            .m3(.bodySmall)
                            .foregroundColor(M3.onSurfaceVariant)
                    }
                }
                Spacer()
                M3Interruptor(ligado: ligado)
                    .accessibilityHidden(true)
            }
            .padding(.horizontal, 16)
            .padding(.vertical, 8)
            .contentShape(Rectangle())
        }
        .buttonStyle(M3EstiloDeLinha())
        .padding(.horizontal, 8)
        .accessibilityElement(children: .combine)
        .accessibilityValue(ligado ? "ligado" : "desligado")
        .accessibilityAddTraits(.isButton)
    }
}

/// Interruptor do Material 3: ligado, trilho primário com polegar maior (on-primary) e check;
/// desligado, trilho com contorno e polegar pequeno. Só desenho: quem responde ao toque é a linha.
struct M3Interruptor: View {
    let ligado: Bool
    @Environment(\.accessibilityReduceMotion) private var reduzirMovimento

    var body: some View {
        ZStack(alignment: ligado ? .trailing : .leading) {
            Capsule()
                .fill(ligado ? M3.primary : M3.surfaceContainerHighest)
                .overlay(Capsule().stroke(ligado ? Color.clear : M3.outline, lineWidth: 2))
            Circle()
                .fill(ligado ? M3.onPrimary : M3.outline)
                .frame(width: ligado ? 24 : 16, height: ligado ? 24 : 16)
                .overlay(
                    Group {
                        if ligado { M3Icone(nome: "check", tamanho: 16).foregroundColor(M3.primary) }
                    }
                )
                .padding(.horizontal, ligado ? 2 : 6)
        }
        .frame(width: 52, height: 32)
        .animation(reduzirMovimento ? nil : M3.Mola.padrao, value: ligado)
    }
}

/// Estilo de botão de linha/texto com a camada de estado arredondada (hover 8%, clique 10%).
/// Usado nas linhas de interruptor, na lista de alunos e no nome do aluno no chat.
struct M3EstiloDeLinha: ButtonStyle {
    var canto: CGFloat = M3.Canto.grande
    @Environment(\.isEnabled) private var ativo

    func makeBody(configuration: Configuration) -> some View {
        configuration.label
            .modifier(M3CamadaDeEstado(cor: M3.onSurface,
                                       formato: AnyShape(RoundedRectangle(cornerRadius: canto, style: .continuous)),
                                       pressionado: configuration.isPressed))
            .opacity(ativo ? 1 : 0.38)
    }
}

// MARK: - Divisor

/// Linha de 1 pt em `outlineVariant`. `recuo` 0 = largura total; 16 = recuada dos dois lados.
struct M3Divisor: View {
    var recuo: CGFloat = 0

    var body: some View {
        Rectangle().fill(M3.outlineVariant).frame(height: 1)
            .padding(.horizontal, recuo)
            .accessibilityHidden(true)
    }
}

// MARK: - Contador (badge)

struct M3Contador: View {
    let valor: Int
    /// Neutro para quantidades (alunos, arquivos); vermelho para o que não foi lido;
    /// âmbar para quem está esperando a vez (mãos levantadas).
    var neutro = false
    var atencao = false

    var body: some View {
        Text(valor > 99 ? "99+" : "\(valor)")
            .font(M3Tipo.fonte(tamanho: 11, peso: 600).monospacedDigit())
            .foregroundColor(frente)
            .padding(.horizontal, 5)
            .frame(minWidth: 18, minHeight: 18)
            .background(Capsule().fill(fundo))
            .overlay(Capsule().stroke(M3.surface, lineWidth: 2))
            .animation(M3.Mola.efeito, value: atencao)
    }

    private var fundo: Color {
        atencao ? M3.atencaoForte : neutro ? M3.secondaryContainer : M3.danger
    }

    private var frente: Color {
        atencao ? M3.onAtencaoForte : neutro ? M3.onSecondaryContainer : .white
    }
}

// MARK: - Superfície com cantos grandes (cartões e painéis)

extension View {
    func m3Superficie(_ cor: Color = M3.surfaceContainer, canto: CGFloat = M3.Canto.extraGrande) -> some View {
        background(RoundedRectangle(cornerRadius: canto, style: .continuous).fill(cor))
            .clipShape(RoundedRectangle(cornerRadius: canto, style: .continuous))
    }
}
