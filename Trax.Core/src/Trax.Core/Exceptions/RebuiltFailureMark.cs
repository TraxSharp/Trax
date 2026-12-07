namespace Trax.Core.Exceptions;

/// <summary>
/// The value <see cref="RebuiltFailure.Mark{TException}"/> stores. Internal, so nothing outside
/// Trax.Core can make one and an exception cannot be marked as rebuilt by accident.
/// </summary>
internal sealed class RebuiltFailureMark
{
    internal static readonly RebuiltFailureMark Instance = new();

    private RebuiltFailureMark() { }
}
