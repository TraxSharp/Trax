using System.Globalization;

namespace Trax.Client;

/// <summary>
/// Thrown by <see cref="TraxClient.SubscribeAsync{TVariables, TResult}"/>'s own handler when its buffer is full: the
/// stream ends as <see cref="TraxStreamEndReason.Lost"/> with this message, never as a handler that threw.
/// </summary>
internal sealed class StreamFellBehindException(int held)
    : Exception(
        string.Create(
            CultureInfo.InvariantCulture,
            $"The stream was lost: the loop fell {held} events behind, the most the subscription buffer holds, so the events after them were not kept. Read again what was missed."
        )
    );
