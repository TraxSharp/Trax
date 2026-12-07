using Trax.Samples.ContractSchema.E2E.Ollo.Trains.Briefs.Brief.Junctions;

namespace Trax.Samples.ContractSchema.E2E.Ollo.Trains.Briefs.Brief;

/// <summary>Answers Query.brief. What waits on the caller, in these repositories (none: everything). Feature `brief`.</summary>
// [TraxAuthorize] admits any signed-in caller. Decide who may call this field: narrow it with Roles
// or Policy, or mark the train [TraxAllowAnonymous] instead if anyone may, as the schema may say.
[global::Trax.Effect.Attributes.TraxAuthorize]
public class BriefTrain
    : global::Trax.Effect.Services.ServiceTrain.ServiceTrain<
        BriefInput,
        global::Trax.Samples.ContractSchema.E2E.Ollo.Trains.Models.Brief
    >,
        IBriefTrain
{
    protected override global::System.Threading.Tasks.Task<global::Trax.Core.Functional.Either<
        global::System.Exception,
        global::Trax.Samples.ContractSchema.E2E.Ollo.Trains.Models.Brief
    >> Junctions() => Chain<BriefJunction>().Resolve();
}
