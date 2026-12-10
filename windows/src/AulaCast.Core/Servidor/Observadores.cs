namespace AulaCast.Core;

// Interfaces segregadas dos eventos que o servidor manda ao app (EventObserverProtocols.swift).

public interface IChatObserver
{
    void DidReceiveChatMessage(ChatMessage message);
}

/// O `displayName` é sempre o nome aceito no IDENTIFY, nunca o que a mensagem trouxer.
public interface IHandRaiseObserver
{
    void DidToggleHandRaise(string clientId, string displayName, bool isRaised);
}

public interface IClientObserver
{
    void DidClientConnect(ConnectedClient client);
    void DidClientDisconnect(string clientId);
}

public interface IStudentPresenceObserver
{
    void DidIdentifyStudent(string clientId, string name);
    void DidChangeWatching(string clientId, bool isWatching);
    void DidReceiveEnvironment(string clientId, string userAgent);
}

public interface IPollObserver
{
    void DidReceivePollVote(string clientId, string pollId, IReadOnlyList<string> options);
}

/// `type` é `GAME_JOIN`, `GAME_LEAVE`, `GAME_BET` (`amount`) ou `GAME_ACTION` (`action`: hit/stand/double).
public interface IGameObserver
{
    void DidReceiveGameMessage(string clientId, string type, int? amount, string? action);
}
