using System.Text.Json.Nodes;

namespace Trax.StateMachine.Client;

/// <summary>What an instance's change stream delivers.</summary>
public abstract record StreamMessage
{
    private StreamMessage() { }

    /// <summary>
    /// Why the stream ended, when this message ends it; null for a message after which it goes on
    /// (<see cref="Changed"/>, <see cref="Reload"/>). <see cref="Gone"/> is <see cref="StreamEndReason.Completed"/>,
    /// <see cref="ClientOutdated"/> and <see cref="Refused"/> are <see cref="StreamEndReason.Refused"/>, and
    /// <see cref="Ended"/> carries its own.
    /// </summary>
    public virtual StreamEndReason? EndReason => null;

    /// <summary>The instance as it is now. The first message of every new stream is one.</summary>
    public sealed record Changed(ServerSnapshot Snapshot) : StreamMessage;

    /// <summary>
    /// The instance is gone. <see cref="NotFound"/> is true when the server answered <c>NOT_FOUND</c>, which it
    /// answers alike for an instance that is missing and one that is not the caller's; false when it was deleted.
    /// </summary>
    public sealed record Gone(bool NotFound) : StreamMessage
    {
        /// <inheritdoc/>
        public override StreamEndReason? EndReason => StreamEndReason.Completed;
    }

    /// <summary>The server asks for the instance to be read again: anything may have been missed.</summary>
    public sealed record Reload : StreamMessage;

    /// <summary>The server no longer serves this client's version of the machine.</summary>
    public sealed record ClientOutdated : StreamMessage
    {
        /// <inheritdoc/>
        public override StreamEndReason? EndReason => StreamEndReason.Refused;
    }

    /// <summary>
    /// The stream ended for good: subscribing again would get the same answer. The host refused the socket, closing it
    /// with 4401 or 4403 or answering its upgrade 401 or 403, and <see cref="Code"/> is <c>UNAUTHENTICATED</c> for 4401
    /// and 401, <c>FORBIDDEN</c> for 4403 and 403, with a <see cref="Message"/> that names the code the host closed or
    /// answered with. Or the host refused the stream itself with a GraphQL error coded <c>TRAX_AUTHORIZATION</c> or
    /// <c>AUTH_NOT_AUTHORIZED</c> (<c>FORBIDDEN</c>) or <c>AUTH_NOT_AUTHENTICATED</c> (<c>UNAUTHENTICATED</c>); or with
    /// a code the caller named terminal (<see cref="GraphQLMachineServerOptions.TerminalStreamErrors"/>), which is the
    /// <see cref="Code"/>.
    /// </summary>
    public sealed record Refused(string Code, string Message) : StreamMessage
    {
        /// <inheritdoc/>
        public override StreamEndReason? EndReason => StreamEndReason.Refused;
    }

    /// <summary>
    /// The stream ended for good for a reason other than the host finishing it or refusing it, and the controller
    /// stops with <see cref="Code"/> and <see cref="Message"/>. <see cref="Reason"/> is
    /// <see cref="StreamEndReason.Lost"/> when the socket kept dropping it past
    /// <see cref="GraphQLMachineServerOptions.MaxResubscribeAttempts"/> tries in a row, coded
    /// <see cref="ClientProblemCodes.StreamLost"/>; or <see cref="StreamEndReason.Failed"/> when there is no stream to
    /// follow (the socket was disposed, its <c>Subscribe</c> threw, or the stream's handler threw), coded
    /// <see cref="ClientProblemCodes.TransportError"/>.
    /// </summary>
    public sealed record Ended(StreamEndReason Reason, string Code, string Message) : StreamMessage
    {
        /// <inheritdoc/>
        public override StreamEndReason? EndReason => Reason;
    }
}
