namespace Trax.Effect.Data.Services.Drain;

/// <summary>
/// A drain that refused: another's drain was in force, work was still busy at the timeout, or its drain was ended or
/// replaced while it waited. <c>RunTraxAsync</c> logs the message, disposes the host and lets it escape, so the process
/// ends non-zero whatever <c>Main</c> returns. The message is the whole story, so the runtime prints it as one line,
/// with no stack trace.
/// </summary>
internal sealed class DrainRefusedException(string message) : InvalidOperationException(message)
{
    public override string ToString() => $"{GetType().FullName}: {Message}";
}
