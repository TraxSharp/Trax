using Trax.Samples.ContractSchema.E2E.Ollo.Trains.JoinSessions.JoinSession.Junctions;

namespace Trax.Samples.ContractSchema.E2E.Ollo.Trains.JoinSessions.JoinSession;

/// <summary>Answers Mutation.joinSession. Join a session, only when the person presses Join. Feature `sessions`.</summary>
// [TraxAuthorize] admits any signed-in caller. Decide who may call this field: narrow it with Roles
// or Policy. The field is idempotent: its answers are kept per caller, so it stays signed-in only.
[global::Trax.Effect.Attributes.TraxAuthorize]
public class JoinSessionTrain
    : global::Trax.Effect.Services.ServiceTrain.ServiceTrain<
        global::Trax.Samples.ContractSchema.E2E.Ollo.Trains.Models.JoinInput,
        global::Trax.Samples.ContractSchema.E2E.Ollo.Trains.Models.SessionResult
    >,
        IJoinSessionTrain
{
    protected override global::System.Threading.Tasks.Task<global::Trax.Core.Functional.Either<
        global::System.Exception,
        global::Trax.Samples.ContractSchema.E2E.Ollo.Trains.Models.SessionResult
    >> Junctions() => Chain<JoinSessionJunction>().Resolve();
}
