using Trax.Samples.ContractSchema.E2E.Ollo.Trains.SessionChangeds.SessionChanged.Junctions;

namespace Trax.Samples.ContractSchema.E2E.Ollo.Trains.SessionChangeds.SessionChanged;

/// <summary>Answers each event on the topic of Subscription.sessionChanged for its subscriber. Pushed when a session the caller has joined changes: its state, its targets, its actions, its people. Refused for a session the caller hasn't joined. Ollo re-reads `session` when the socket is refused or drops, and every 60 seconds while there is no socket.</summary>
// [TraxAuthorize] admits any signed-in caller. Decide who may call this field: narrow it with Roles
// or Policy, or mark the train [TraxAllowAnonymous] instead if anyone may, as the schema may say.
[global::Trax.Effect.Attributes.TraxAuthorize]
public class SessionChangedTrain
    : global::Trax.Effect.Services.ServiceTrain.ServiceTrain<
        SessionChangedInput,
        global::Trax.Samples.ContractSchema.E2E.Ollo.Trains.Models.Session
    >,
        ISessionChangedTrain
{
    protected override global::System.Threading.Tasks.Task<global::Trax.Core.Functional.Either<
        global::System.Exception,
        global::Trax.Samples.ContractSchema.E2E.Ollo.Trains.Models.Session
    >> Junctions() => Chain<SessionChangedJunction>().Resolve();
}
