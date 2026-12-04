using Trax.Api.Auth;
using Trax.Core.Extensions;
using Trax.StateMachine.Persistence;

namespace Trax.Samples.ContractSchema.Widgets.Auth;

/// <summary>Maps the signed-in caller to the user key their participations are kept under.</summary>
public sealed class CallerSnapshotPrincipal(TraxCaller caller) : ISnapshotPrincipal
{
    public string? CurrentUserKey => caller.IsAuthenticated ? caller.Principal.NotNull().Id : null;
}
