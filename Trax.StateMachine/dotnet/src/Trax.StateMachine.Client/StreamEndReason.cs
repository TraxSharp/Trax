namespace Trax.StateMachine.Client;

/// <summary>
/// Why a change stream ended for good (<see cref="StreamMessage.EndReason"/>), the same four reasons in the C#,
/// TypeScript and Rust clients.
/// </summary>
public enum StreamEndReason
{
    /// <summary>
    /// The host finished it: the instance is gone, or the server answered <c>NOT_FOUND</c>
    /// (<see cref="StreamMessage.Gone"/>).
    /// </summary>
    Completed,

    /// <summary>
    /// The host turned the caller away (<see cref="StreamMessage.Refused"/> and <see cref="StreamMessage.ClientOutdated"/>):
    /// a 4401 or 4403 close, an upgrade answered 401 or 403, an authorization error, a code the caller named terminal,
    /// or <c>CLIENT_OUTDATED</c>. It is not subscribed again: the host would answer the same.
    /// </summary>
    Refused,

    /// <summary>
    /// The socket kept dropping the stream, and it could not be subscribed again within
    /// <see cref="GraphQLMachineServerOptions.MaxResubscribeAttempts"/> tries in a row
    /// (<see cref="StreamMessage.Ended"/>, coded <see cref="ClientProblemCodes.StreamLost"/>).
    /// </summary>
    Lost,

    /// <summary>
    /// Anything else that ended it (<see cref="StreamMessage.Ended"/>, coded
    /// <see cref="ClientProblemCodes.TransportError"/>): a socket that follows no more subscriptions, a socket whose
    /// <c>Subscribe</c> threw, or a handler that threw.
    /// </summary>
    Failed,
}
