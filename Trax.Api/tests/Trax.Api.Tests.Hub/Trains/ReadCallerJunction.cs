using Trax.Api.Auth;
using Trax.Core.Junction;

namespace Trax.Api.Tests.Hub.Trains;

public class ReadCallerJunction(TraxPrincipal caller) : Junction<CallerInput, CallerOutput>
{
    public override Task<CallerOutput> Run(CallerInput input) =>
        Task.FromResult(new CallerOutput { Id = caller.Id });
}
