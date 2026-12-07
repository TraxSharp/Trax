using Trax.Samples.ContractSchema.E2E.Ollo.Trains.LeaveSessions.LeaveSession.Junctions;

namespace Trax.Samples.ContractSchema.E2E.Ollo.Trains.LeaveSessions.LeaveSession;

/// <summary>Answers Mutation.leaveSession. Leave a session, when the person presses Leave or the recording stops.</summary>
// [TraxAuthorize] admits any signed-in caller. Decide who may call this field: narrow it with Roles
// or Policy. The field is idempotent: its answers are kept per caller, so it stays signed-in only.
[global::Trax.Effect.Attributes.TraxAuthorize]
public class LeaveSessionTrain
    : global::Trax.Effect.Services.ServiceTrain.ServiceTrain<
        global::Trax.Samples.ContractSchema.E2E.Ollo.Trains.Models.LeaveInput,
        global::Trax.Samples.ContractSchema.E2E.Ollo.Trains.Models.SessionResult
    >,
        ILeaveSessionTrain
{
    protected override global::System.Threading.Tasks.Task<global::Trax.Core.Functional.Either<
        global::System.Exception,
        global::Trax.Samples.ContractSchema.E2E.Ollo.Trains.Models.SessionResult
    >> Junctions() => Chain<LeaveSessionJunction>().Resolve();
}
