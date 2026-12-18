using Trax.Core.Functional;
using Trax.Effect.Attributes;
using Trax.Effect.Services.ServiceTrain;

namespace Trax.Api.Tests.Hub.Trains;

/// <summary>Answers the caller's principal id: query { discover { caller(input: { note: "" }) { id } } }.</summary>
[TraxAuthorize(Roles = "Customer")]
[TraxQuery(Description = "Who called")]
public class CallerTrain : ServiceTrain<CallerInput, CallerOutput>, ICallerTrain
{
    protected override Task<Either<Exception, CallerOutput>> Junctions() =>
        Chain<ReadCallerJunction>().Resolve();
}
