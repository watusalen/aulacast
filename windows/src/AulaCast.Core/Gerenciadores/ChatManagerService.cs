using System.Collections.ObjectModel;

namespace AulaCast.Core;

/// Histórico do chat e mensagem fixada (`ChatManagerService`).
public sealed class ChatManagerService : Observavel
{
    /// Teto do histórico em memória: descarta as mais antigas.
    public const int MaxMessages = 500;

    private readonly List<ChatMessage> messages = new();
    public IReadOnlyList<ChatMessage> Messages => messages;

    private ChatMessage? pinnedMessage;
    /// A mensagem que o anfitrião fixou, ou `null`. Guardada como cópia: o histórico descarta as antigas.
    public ChatMessage? PinnedMessage { get => pinnedMessage; private set => Definir(ref pinnedMessage, value); }

    public void AddMessage(ChatMessage message)
    {
        messages.Add(message);
        if (messages.Count > MaxMessages) messages.RemoveRange(0, messages.Count - MaxMessages);
        Avisar(nameof(Messages));
    }

    public void SendProfMessage(string text)
    {
        var t = Texto.Aparar(text);
        if (t.Length == 0) return;
        AddMessage(new ChatMessage("Anfitrião", t, IsProf: true));
    }

    /// Fixa uma mensagem do anfitrião. Devolve se algo mudou. Mensagem de participante não se fixa.
    public bool Pin(ChatMessage message)
    {
        if (!message.IsProf || PinnedMessage?.Id == message.Id) return false;
        PinnedMessage = message;
        return true;
    }

    public bool Unpin()
    {
        if (PinnedMessage == null) return false;
        PinnedMessage = null;
        return true;
    }
}
