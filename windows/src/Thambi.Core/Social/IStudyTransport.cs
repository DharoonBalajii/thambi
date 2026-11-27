namespace Thambi.Core.Social;

public abstract record TransportEvent
{
    public sealed record Found(Guid Id, string Name) : TransportEvent;
    public sealed record Lost(Guid Id) : TransportEvent;
    /// <summary>Someone asks to connect; <paramref name="Hello"/> is what they sent along.</summary>
    public sealed record Invited(Guid Id, byte[] Hello) : TransportEvent;
    public sealed record Connected(Guid Id) : TransportEvent;
    public sealed record Disconnected(Guid Id) : TransportEvent;
    public sealed record Received(Guid Id, byte[] Data) : TransportEvent;
}

/// <summary>
/// How friends' PCs reach each other (StudySocialTransport in the Mac app). The store only knows
/// "people nearby", "connected" and "data arrived", so a backend can be added later as another
/// transport without changing the rest.
/// </summary>
public interface IStudyTransport : IDisposable
{
    event Action<TransportEvent>? Event;
    void Start(StudyProfile profile);
    void Stop();
    /// <summary>Connects, then sends the hello made for this connection's channel binding.</summary>
    void Invite(Guid id, Func<byte[], byte[]?> helloForBinding);
    void AnswerInvitation(Guid id, bool accept);
    bool Send(Guid id, byte[] data);
    void Disconnect(Guid id);
    /// <summary>A secret only the two ends of this encrypted connection know, for proving the friendship token.</summary>
    byte[]? ChannelBinding(Guid id);
}
