namespace Trax.Client;

/// <summary>
/// Why a followed stream ended (<see cref="TraxStreamEvent{T}.Ended.Reason"/>): what a caller who falls back to reading
/// again decides on.
/// </summary>
public enum TraxStreamEndReason
{
    /// <summary>The host completed the stream.</summary>
    Completed,

    /// <summary>
    /// The host turned the stream away: it refused the connection (a 4401 or 4403 close, its <c>connection_init</c>
    /// included, or an upgrade answered 401 or 403) or the subscribe (an <c>error</c> message). The stream is not
    /// subscribed again, since the host would give the same answer: read instead.
    /// </summary>
    Refused,

    /// <summary>
    /// The socket dropped the stream and it could not be subscribed again within
    /// <see cref="TraxClientOptions.MaxResubscribeAttempts"/> tries in a row: read instead, and follow again later.
    /// </summary>
    Lost,

    /// <summary>
    /// Anything else: a frame with errors or that does not fit the document's result, no socket to follow it over, a
    /// handler that threw, or a transport whose <c>Subscribe</c> threw. <see cref="TraxStreamEvent{T}.Ended.Errors"/>
    /// or <see cref="TraxStreamEvent{T}.Ended.Failure"/> says which.
    /// </summary>
    Failed,
}
