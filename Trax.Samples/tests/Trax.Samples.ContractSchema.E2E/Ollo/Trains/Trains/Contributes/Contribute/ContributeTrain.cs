using Trax.Samples.ContractSchema.E2E.Ollo.Trains.Contributes.Contribute.Junctions;

namespace Trax.Samples.ContractSchema.E2E.Ollo.Trains.Contributes.Contribute;

/// <summary>Answers Mutation.contribute. Send what the person pressed Send on to a session.</summary>
// [TraxAuthorize] admits any signed-in caller. Decide who may call this field: narrow it with Roles
// or Policy, or mark the train [TraxAllowAnonymous] instead if anyone may, as the schema may say.
[global::Trax.Effect.Attributes.TraxAuthorize]
public class ContributeTrain
    : global::Trax.Effect.Services.ServiceTrain.ServiceTrain<
        global::Trax.Samples.ContractSchema.E2E.Ollo.Trains.Models.ContributeInput,
        global::Trax.Samples.ContractSchema.E2E.Ollo.Trains.Models.ContributionResult
    >,
        IContributeTrain
{
    protected override global::System.Threading.Tasks.Task<global::Trax.Core.Functional.Either<
        global::System.Exception,
        global::Trax.Samples.ContractSchema.E2E.Ollo.Trains.Models.ContributionResult
    >> Junctions() => Chain<ContributeJunction>().Resolve();
}
