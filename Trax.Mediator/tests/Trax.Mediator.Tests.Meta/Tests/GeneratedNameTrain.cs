using Trax.Core.Functional;
using Trax.Effect.Services.ServiceTrain;

namespace Trax.Mediator.Tests.Meta.Tests;

/// <summary>
/// A partial train with no interface of its own. Trax.Effect's generator writes
/// <c>IGeneratedNameTrain</c> for it; <see cref="InterfaceFullNameInvariantTests"/> checks the
/// name it is registered by.
/// </summary>
public sealed partial class GeneratedNameTrain : ServiceTrain<string, string>
{
    protected override Task<Either<Exception, string>> Junctions() => Task.FromResult(Resolve());
}
