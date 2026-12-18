using Trax.Effect.Configuration.TraxEffectBuilder;
using Trax.Effect.Data.Extensions;
using Trax.Effect.JunctionProvider.Logging.Extensions;
using Trax.Effect.Provider.Parameter.Extensions;

namespace Trax.Effect.JunctionProvider.Progress.Extensions;

/// <summary>
/// Adds <c>RecordRuns</c> to the effect builder: the effects that record what each run did, in
/// one call.
/// </summary>
/// <seealso href="https://traxsharp.net/docs/sdk-reference/configuration/record-runs">SDK reference</seealso>
public static class RecordRunsExtensions
{
    /// <summary>
    /// Records each run's input and output (<c>SaveTrainParameters</c>), logs each junction
    /// (<c>AddJunctionLogger</c>), keeps the junction a run is on and honours a cancel between
    /// junctions (<c>AddJunctionProgress</c>), records the answer to every question a run asks
    /// (<c>AddDecisionRecording</c>), and publishes and stores each step (<c>AddJunctionEvents</c>).
    /// The same as calling the five, in that order, with their defaults.
    /// </summary>
    /// <param name="builder">The effect builder, after a data provider.</param>
    /// <param name="junctionData">
    /// Whether the junction log carries each junction's serialized output
    /// (<c>AddJunctionLogger(serializeJunctionData: true)</c>). Off unless asked for: a junction's
    /// output can hold what its run's input and output do not.
    /// </param>
    /// <returns>The same builder, for chaining.</returns>
    public static TraxEffectBuilderWithData RecordRuns(
        this TraxEffectBuilderWithData builder,
        bool junctionData = false
    )
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder
            .SaveTrainParameters()
            .AddJunctionLogger(serializeJunctionData: junctionData)
            .AddJunctionProgress()
            .AddDecisionRecording()
            .AddJunctionEvents();
    }
}
