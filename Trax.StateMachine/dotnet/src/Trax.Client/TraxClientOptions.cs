using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization.Metadata;

namespace Trax.Client;

/// <summary>How a <see cref="TraxClient"/> reads answers and follows streams.</summary>
public sealed record TraxClientOptions
{
    /// <summary>
    /// The options variables are written and data read with; <see cref="TraxJson.Options"/> when null. The client
    /// reads them with a copy that leaves every unset <see cref="Optional{T}"/> out of the JSON, whatever their
    /// resolver: a source-generated <see cref="System.Text.Json.Serialization.JsonSerializerContext"/> included, which
    /// is what a trimmed or native AOT app passes here.
    /// </summary>
    public JsonSerializerOptions? Json { get; init; }

    /// <summary>
    /// Delays before subscribing again after the socket dropped a stream. The last repeats for as long as the stream
    /// is followed; they start over once a subscription delivers a frame. <see cref="TraxClient.DefaultResubscribeDelays"/>
    /// when null or empty. Each is a step: the wait is drawn at random between half of it and the whole, so the
    /// streams a host dropped together do not all come back together.
    /// </summary>
    public IReadOnlyList<TimeSpan>? ResubscribeDelays { get; init; }

    /// <summary>
    /// How many times in a row a dropped stream is subscribed again without the new subscription delivering a frame
    /// before the stream ends as <see cref="TraxStreamEndReason.Lost"/>. The count starts over each time a
    /// subscription delivers a frame; one that starts (its subscribe going out over an acknowledged connection) and
    /// drops before a frame does not start it over. <see cref="TraxClient.DefaultMaxResubscribeAttempts"/>
    /// (5) unless set; set it to null to subscribe again for as long as the stream is followed, and to zero to end it
    /// as lost at the first drop. It must not be below zero.
    /// </summary>
    public int? MaxResubscribeAttempts { get; init; } = TraxClient.DefaultMaxResubscribeAttempts;

    /// <summary>
    /// How many events <see cref="TraxClient.SubscribeAsync{TVariables, TResult}"/> holds for a loop that has not read
    /// them yet; <see cref="TraxClient.DefaultSubscriptionBufferSize"/> (256) unless set. An event that would go past
    /// it ends the stream as <see cref="TraxStreamEndReason.Lost"/> instead of being dropped or held: the loop reads
    /// the events already held, then the end, and reads again what it missed. It must be at least one and below
    /// <see cref="int.MaxValue"/>.
    /// <see cref="TraxClient.Subscribe{TVariables, TResult}"/> holds nothing, and ignores it.
    /// </summary>
    public int SubscriptionBufferSize { get; init; } = TraxClient.DefaultSubscriptionBufferSize;

    /// <summary>The clock the resubscribe delays run on; the system's when null.</summary>
    public TimeProvider? Time { get; init; }

    // Where each resubscribe wait is drawn from, a number from 0 to 1; the system's random numbers when null. A test pins it.
    internal Func<double>? Random { get; init; }
}
