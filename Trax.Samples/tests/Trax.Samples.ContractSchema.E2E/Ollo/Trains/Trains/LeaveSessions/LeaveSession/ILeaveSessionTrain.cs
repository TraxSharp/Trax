namespace Trax.Samples.ContractSchema.E2E.Ollo.Trains.LeaveSessions.LeaveSession;

/// <summary>Answers Mutation.leaveSession. Leave a session, when the person presses Leave or the recording stops.</summary>
public interface ILeaveSessionTrain
    : global::Trax.Effect.Services.ServiceTrain.IServiceTrain<
        global::Trax.Samples.ContractSchema.E2E.Ollo.Trains.Models.LeaveInput,
        global::Trax.Samples.ContractSchema.E2E.Ollo.Trains.Models.SessionResult
    >;
