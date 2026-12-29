using Trax.Effect.Services.EffectJunction;

namespace Trax.Api.Tests.Stress.Fakes.Trains;

public sealed class StressFetch : EffectJunction<StressProbeInput, StressFetched>
{
    public override Task<StressFetched> Run(StressProbeInput input) =>
        Task.FromResult(new StressFetched(input.Value));
}
