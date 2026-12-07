namespace Trax.Core.Exceptions;

/// <summary>
/// Reads the failure class an exception already carries, for every place Trax records a failure:
/// a junction, and a decision.
/// </summary>
internal static class FailureClassification
{
    /// <summary>
    /// The classification an exception already carries, from wherever it was first recorded.
    /// </summary>
    /// <remarks>
    /// A failure that reached this junction from somewhere that classified it, such as a remote
    /// worker or a nested train, keeps that answer. The data attached here replaces whatever the
    /// exception carried before, so without this the class would be dropped on the way through.
    ///
    /// <para>The class is read only from the <see cref="TrainExceptionData"/> attached to the
    /// exception's <see cref="Exception.Data"/>, which only code puts there: Trax's junctions, and
    /// the calling side of a remote run, which rebuilds the runner's structured reply. An
    /// exception's message is never read as a record, whatever its type, because a message is
    /// often a remote system's text, and reading a class out of it would let that text choose
    /// whether the failure is retried. A value outside <see cref="FailureClass"/> is carried as
    /// <see cref="FailureClass.Unclassified"/>, as the remote wire already does.</para>
    /// </remarks>
    internal static FailureClass? Carried(Exception e) =>
        e.Data["TrainExceptionData"] is TrainExceptionData attached
            ? Defined(attached.FailureClass)
            : null;

    private static FailureClass? Defined(FailureClass? failureClass) =>
        failureClass is { } value && !Enum.IsDefined(value)
            ? FailureClass.Unclassified
            : failureClass;
}
