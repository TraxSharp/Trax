using Trax.Samples.ContractSchema.E2E.Ollo.Trains.Sessions.Session.Junctions;

namespace Trax.Samples.ContractSchema.E2E.Ollo.Trains.Sessions.Session;

/// <summary>Answers Query.session. One live session as the caller sees it now, targets included. Ollo reads it on join, after each contribution, on refresh, and when the push is refused or lost. Feature `sessions`.</summary>
// [TraxAuthorize] admits any signed-in caller. Decide who may call this field: narrow it with Roles
// or Policy, or mark the train [TraxAllowAnonymous] instead if anyone may, as the schema may say.
[global::Trax.Effect.Attributes.TraxAuthorize]
public class SessionTrain
    : global::Trax.Effect.Services.ServiceTrain.ServiceTrain<
        SessionInput,
        global::Trax.Samples.ContractSchema.E2E.Ollo.Trains.Models.Session?
    >,
        ISessionTrain
{
    protected override global::System.Threading.Tasks.Task<global::Trax.Core.Functional.Either<
        global::System.Exception,
        global::Trax.Samples.ContractSchema.E2E.Ollo.Trains.Models.Session?
    >> Junctions() => Chain<SessionJunction>().Resolve();
}
