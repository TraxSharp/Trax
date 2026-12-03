namespace Trax.Effect.Data.Services.Drain;

/// <summary>
/// A drain that refused: another's drain was in force, work was still busy at the timeout, or its drain was ended or
/// replaced while it waited. <c>RunTraxAsync</c> logs the message and sets a non-zero exit code rather than letting it
/// escape as a crash, since the message is the whole story and the deploy reads it from the log.
/// </summary>
internal sealed class DrainRefusedException(string message) : InvalidOperationException(message);
