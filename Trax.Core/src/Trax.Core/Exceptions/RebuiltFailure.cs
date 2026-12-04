using System.ComponentModel;

namespace Trax.Core.Exceptions;

/// <summary>
/// Marks an exception Trax rebuilt from a failure recorded somewhere else, such as a remote
/// runner's reply, and attaches the record it was rebuilt from.
/// </summary>
/// <remarks>
/// A rebuilt failure carries the record as <see cref="TrainExceptionData"/> in
/// <c>Data["TrainExceptionData"]</c>, where Trax reads a failure's type, junction, message and
/// class. The mark tells the calling side that the original exception is gone, so its classifier is
/// not asked about the rebuilt one (Trax.Docs/adr/0020). The mark's value is a type only Trax.Core
/// can create, so neither consumer code nor any text, such as an exception's message, can set it.
/// No exception's message is read as a record.
/// </remarks>
/// <seealso href="https://traxsharp.net/docs/sdk-reference/trains-and-junctions/train-exception">SDK reference</seealso>
[EditorBrowsable(EditorBrowsableState.Never)]
public static class RebuiltFailure
{
    /// <summary>The <see cref="Exception.Data"/> key the mark is stored under.</summary>
    internal const string DataKey = "Trax.RebuiltFailure";

    /// <summary>
    /// Attaches <paramref name="record"/> to <paramref name="exception"/> and marks it as rebuilt
    /// from that record.
    /// </summary>
    /// <param name="exception">The exception the record was rebuilt as.</param>
    /// <param name="record">The failure as it was recorded where it happened.</param>
    /// <returns><paramref name="exception"/>, for throwing.</returns>
    public static TException Mark<TException>(TException exception, TrainExceptionData record)
        where TException : Exception
    {
        ArgumentNullException.ThrowIfNull(exception);
        ArgumentNullException.ThrowIfNull(record);
        exception.Data["TrainExceptionData"] = record;
        exception.Data[DataKey] = RebuiltFailureMark.Instance;
        return exception;
    }

    /// <summary>
    /// Whether <paramref name="exception"/> was rebuilt from a recorded failure by
    /// <see cref="Mark{TException}"/>.
    /// </summary>
    public static bool Is(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        return exception.Data[DataKey] is RebuiltFailureMark;
    }
}
