using Trax.Core.Functional;
using Trax.Effect.Services.EffectJunction;

namespace Trax.Api.Tests.Stress.Fakes.Trains;

/// <summary>Fails while <see cref="Fail"/> is set, so a run stops after its checkpoint.</summary>
public sealed class StressFinish : EffectJunction<StressFetched, Unit>
{
    /// <summary>Whether the next run fails here.</summary>
    public static bool Fail { get; set; }

    public override Task<Unit> Run(StressFetched input) =>
        Fail ? throw new TimeoutException("StressFinish timed out") : Task.FromResult(Unit.Default);
}
