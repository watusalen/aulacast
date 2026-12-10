namespace AulaCast.Core;

/// Um frame WebSocket já decodificado, máscara removida (`WebSocketFrame`).
public sealed record WebSocketFrame(byte Opcode, byte[] Payload)
{
    public bool IsClose => Opcode == 0x8;
    public bool IsPing => Opcode == 0x9;
    public bool IsText => Opcode == 0x1;

    public bool Equals(WebSocketFrame? outro) =>
        outro is not null && Opcode == outro.Opcode && Payload.AsSpan().SequenceEqual(outro.Payload);

    public override int GetHashCode() => HashCode.Combine(Opcode, Payload.Length);
}

/// Resultado de uma rodada do decodificador: os frames completos ou uma violação do protocolo.
public sealed record ResultadoDoDecoder(IReadOnlyList<WebSocketFrame> Frames, bool ViolacaoDeProtocolo)
{
    public static ResultadoDoDecoder Violacao { get; } = new(Array.Empty<WebSocketFrame>(), true);
}

/// Decodificador RFC 6455 com buffer próprio (`WebSocketFrameDecoder`). O TCP não respeita
/// fronteira de mensagem: uma leitura pode trazer dois frames colados ou só metade de um.
public sealed class WebSocketFrameDecoder
{
    internal enum Tipo { Incompleto, Invalido, Frame }

    internal readonly record struct UmFrame(Tipo Tipo, WebSocketFrame? Frame = null, int Consumido = 0, bool Fin = false);

    private readonly List<byte> buffer = new();
    private readonly int maxPayloadBytes;
    /// Do navegador para o servidor tudo vem mascarado (RFC 6455, 5.1). Desligado nos testes, que
    /// leem os frames do próprio servidor.
    private readonly bool exigirMascara;
    private (byte Opcode, List<byte> Payload)? mensagemParcial;

    public WebSocketFrameDecoder(int maxPayloadBytes = 1 << 20, bool exigirMascara = false)
    {
        this.maxPayloadBytes = maxPayloadBytes;
        this.exigirMascara = exigirMascara;
    }

    /// Acrescenta os bytes recebidos e devolve todas as mensagens completas disponíveis.
    public ResultadoDoDecoder Consume(ReadOnlySpan<byte> bytes)
    {
        foreach (var b in bytes) buffer.Add(b);
        var encontrados = new List<WebSocketFrame>();
        while (true)
        {
            var um = ParseSingleFrame(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(buffer), maxPayloadBytes, exigirMascara);
            switch (um.Tipo)
            {
                case Tipo.Incompleto:
                    return new ResultadoDoDecoder(encontrados, false);
                case Tipo.Invalido:
                    DescartarTudo();
                    return ResultadoDoDecoder.Violacao;
                default:
                    buffer.RemoveRange(0, um.Consumido);
                    var (estado, pronto) = Remontar(um.Frame!, um.Fin);
                    if (estado == Remontagem.Invalida) { DescartarTudo(); return ResultadoDoDecoder.Violacao; }
                    if (estado == Remontagem.Pronta) encontrados.Add(pronto!);
                    break;
            }
        }
    }

    public ResultadoDoDecoder Consume(byte[] bytes) => Consume(bytes.AsSpan());

    private enum Remontagem { Aguardando, Pronta, Invalida }

    /// Junta as partes de uma mensagem fragmentada (FIN=0 e continuações com opcode 0).
    private (Remontagem, WebSocketFrame?) Remontar(WebSocketFrame frame, bool fin)
    {
        // Controle (close, ping, pong) nunca é fragmentado e pode vir no meio de uma mensagem partida.
        if (frame.Opcode >= 0x8) return fin ? (Remontagem.Pronta, frame) : (Remontagem.Invalida, null);

        if (frame.Opcode == 0x0)
        {
            if (mensagemParcial is not { } parcial) return (Remontagem.Invalida, null); // continuação órfã
            parcial.Payload.AddRange(frame.Payload);
            if (parcial.Payload.Count > maxPayloadBytes) return (Remontagem.Invalida, null);
            if (fin)
            {
                mensagemParcial = null;
                return (Remontagem.Pronta, new WebSocketFrame(parcial.Opcode, parcial.Payload.ToArray()));
            }
            return (Remontagem.Aguardando, null);
        }

        if (mensagemParcial is not null) return (Remontagem.Invalida, null);
        if (fin) return (Remontagem.Pronta, frame);
        mensagemParcial = (frame.Opcode, new List<byte>(frame.Payload));
        return (Remontagem.Aguardando, null);
    }

    private void DescartarTudo()
    {
        buffer.Clear();
        mensagemParcial = null;
    }

    public void Reset() => DescartarTudo();

    internal static UmFrame ParseSingleFrame(ReadOnlySpan<byte> data, int maxPayloadBytes, bool exigirMascara = false)
    {
        if (data.Length < 2) return new(Tipo.Incompleto);
        byte primeiro = data[0];
        bool fin = (primeiro & 0x80) != 0;
        byte opcode = (byte)(primeiro & 0x0F);
        byte segundo = data[1];
        bool mascarado = (segundo & 0x80) != 0;
        long comprimento = segundo & 0x7F;

        // Bits RSV só valem com extensão negociada, e o servidor não negocia nenhuma.
        if ((primeiro & 0x70) != 0) return new(Tipo.Invalido);
        if (opcode is not (0x0 or 0x1 or 0x2 or 0x8 or 0x9 or 0xA)) return new(Tipo.Invalido);
        if (!mascarado && exigirMascara) return new(Tipo.Invalido);
        // Controle tem no máximo 125 bytes e nunca é fragmentado.
        if (opcode >= 0x8 && (!fin || comprimento > 125)) return new(Tipo.Invalido);
        int offset = 2;

        if (comprimento == 126)
        {
            if (data.Length < 4) return new(Tipo.Incompleto);
            comprimento = (data[2] << 8) | data[3];
            offset = 4;
        }
        else if (comprimento == 127)
        {
            if (data.Length < 10) return new(Tipo.Incompleto);
            long c = 0;
            for (int i = 0; i < 8; i++)
            {
                if (c > (long.MaxValue >> 8)) return new(Tipo.Invalido);
                c = (c << 8) | data[2 + i];
            }
            comprimento = c;
            offset = 10;
        }

        if (comprimento < 0 || comprimento > maxPayloadBytes) return new(Tipo.Invalido);
        int tamanho = (int)comprimento;
        int cabecalho = offset + (mascarado ? 4 : 0);
        int total = cabecalho + tamanho;
        if (data.Length < total) return new(Tipo.Incompleto);

        var payload = new byte[tamanho];
        if (mascarado)
        {
            var mascara = data.Slice(offset, 4);
            var corpo = data.Slice(offset + 4, tamanho);
            for (int i = 0; i < tamanho; i++) payload[i] = (byte)(corpo[i] ^ mascara[i % 4]);
        }
        else
        {
            data.Slice(offset, tamanho).CopyTo(payload);
        }
        return new(Tipo.Frame, new WebSocketFrame(opcode, payload), total, fin);
    }
}

/// Monta frames RFC 6455 no sentido servidor -> cliente, sem máscara (`WebSocketFrameEncoder`).
public static class WebSocketFrameEncoder
{
    public static byte[] TextFrame(string texto) => PayloadFrame(0x1, System.Text.Encoding.UTF8.GetBytes(texto));

    /// Pong de controle devolvendo o payload do ping.
    public static byte[] PongFrame(ReadOnlySpan<byte> payload) => PayloadFrame(0xA, payload);

    /// Close de controle, devolvido ao navegador antes de fechar (sem ele, o navegador registra 1006).
    public static byte[] CloseFrame(ReadOnlySpan<byte> payload = default) =>
        PayloadFrame(0x8, payload.Length > 125 ? payload[..125] : payload);

    private static byte[] PayloadFrame(byte opcode, ReadOnlySpan<byte> payload)
    {
        var frame = new List<byte>(payload.Length + 10) { (byte)(0x80 | (opcode & 0x0F)) };
        long n = payload.Length;
        if (n <= 125) frame.Add((byte)n);
        else if (n <= 0xFFFF) { frame.Add(126); frame.Add((byte)(n >> 8)); frame.Add((byte)n); }
        else
        {
            frame.Add(127);
            for (int d = 56; d >= 0; d -= 8) frame.Add((byte)(n >> d));
        }
        frame.AddRange(payload.ToArray());
        return frame.ToArray();
    }
}
