import Foundation

/// Enquetes da transmissão em CSV (ADR-011), no mesmo formato da lista de presença (`ChamadaCSV`):
/// separador `;`, UTF-8 com BOM, linhas em CRLF. Uma linha por opção.
public enum EnqueteCSV {
    public static let cabecalho = ["Enquete", "Tipo", "Votos anônimos", "Opção", "Votos", "Percentual", "Quem votou"]

    /// "Quem votou" lista os nomes (ordem alfabética) só nas nominais; nas anônimas fica vazio.
    /// O Percentual é a fatia de quem votou. Texto digitado passa por `ChamadaCSV.campo`
    /// (fórmulas viram texto, aspas e `;` escapados). O(E·k·V) para E enquetes, k opções e V votantes.
    public static func gerar(enquetes: [Enquete]) -> Data {
        var linhas = [cabecalho.joined(separator: ";")]
        for e in enquetes {
            let totais = e.totais
            for o in e.opcoes {
                let quem = e.anonima ? "" : e.votos.filter { $0.value.contains(o.id) }
                    .compactMap { e.nomes[$0.key] }
                    .sorted { AttendanceLedger.normalizar($0) < AttendanceLedger.normalizar($1) }
                    .joined(separator: " / ")
                let votos = totais[o.id] ?? 0
                linhas.append([ChamadaCSV.campo(e.pergunta), e.tipo, e.anonima ? "Sim" : "Não", ChamadaCSV.campo(o.texto),
                               String(votos), "\(e.percentual(votos))%", ChamadaCSV.campo(quem)].joined(separator: ";"))
            }
        }
        return Data("\u{FEFF}".utf8) + Data((linhas.joined(separator: "\r\n") + "\r\n").utf8)
    }
}

public enum ResultadoDasEnquetes: Equatable {
    case salvas(arquivo: URL, enquetes: Int)
    case vazia
    case falhou
}

/// Grava `pasta/enquetes-AAAA-MM-DD-HHmm.csv` (hora local), sem nunca sobrescrever (`-2`, `-3`...).
public enum EnqueteWriter {
    public static func salvar(enquetes: [Enquete], fimDaSessao: Date, pasta: URL = PastasDoApp.enquetes,
                              fuso: TimeZone = .current) -> ResultadoDasEnquetes {
        guard !enquetes.isEmpty else { return .vazia }
        let f = DateFormatter()
        f.locale = Locale(identifier: "en_US_POSIX")
        f.timeZone = fuso
        f.dateFormat = "yyyy-MM-dd-HHmm"
        guard let url = ChamadaWriter.gravar(EnqueteCSV.gerar(enquetes: enquetes),
                                             base: "enquetes-\(f.string(from: fimDaSessao))", pasta: pasta)
        else { return .falhou }
        return .salvas(arquivo: url, enquetes: enquetes.count)
    }
}
