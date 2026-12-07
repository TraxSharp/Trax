namespace Trax.Effect.Services.FailureRedactor;

/// <summary>
/// Rewrites a failure's message, and its stack trace, before Trax records them on the run.
/// Register one to keep text such as a connection string or a token that an exception message
/// quotes out of <c>trax.metadata</c> and everything that reads it.
/// </summary>
/// <remarks>
/// Optional: with none registered, the message and stack trace are recorded as they are, cut to
/// their stored length. Register it in the container, for example
/// <c>services.AddSingleton&lt;IFailureRedactor, MyRedactor&gt;()</c>. One is used; the last
/// registration wins. A run executed on a remote worker is redacted by the redactor registered in
/// the worker's process, before its reply leaves it, and again by the calling side's.
///
/// It is applied to the text Trax is about to write, before the text is cut to its stored length
/// (2,000 characters for the message, 4,000 for the stack trace), so what it returns is cut too.
/// It is called for a train's own failure and for a run Trax fails before its train started (a
/// dispatch or a submit that failed). It does not see the exception object; the text it is given
/// may come from a remote runner.
///
/// Throwing is not fatal: the message is recorded as a fixed text saying it was withheld, the
/// stack trace is not recorded, and the redactor's exception is logged where a logger is at hand.
/// A redactor must never be able to leak the text it was asked to hide.
/// </remarks>
/// <seealso href="https://traxsharp.net/docs/sdk-reference/configuration/i-failure-redactor">SDK reference</seealso>
public interface IFailureRedactor
{
    /// <summary>
    /// Returns the message to record in place of <paramref name="message"/>.
    /// </summary>
    /// <param name="message">The failure's message, as Trax would record it.</param>
    string RedactMessage(string message);

    /// <summary>
    /// Returns the stack trace to record in place of <paramref name="stackTrace"/>, or null to
    /// record none. Records it unchanged unless overridden.
    /// </summary>
    /// <param name="stackTrace">The failure's stack trace, as Trax would record it.</param>
    string? RedactStackTrace(string stackTrace) => stackTrace;
}
