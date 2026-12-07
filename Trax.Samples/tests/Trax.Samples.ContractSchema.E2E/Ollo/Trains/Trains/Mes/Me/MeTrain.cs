using Trax.Samples.ContractSchema.E2E.Ollo.Trains.Mes.Me.Junctions;

namespace Trax.Samples.ContractSchema.E2E.Ollo.Trains.Mes.Me;

/// <summary>Answers Query.me. Who Ollo is signed in as, shown in Settings.</summary>
// [TraxAuthorize] admits any signed-in caller. Decide who may call this field: narrow it with Roles
// or Policy, or mark the train [TraxAllowAnonymous] instead if anyone may, as the schema may say.
[global::Trax.Effect.Attributes.TraxAuthorize]
public class MeTrain
    : global::Trax.Effect.Services.ServiceTrain.ServiceTrain<
        MeInput,
        global::Trax.Samples.ContractSchema.E2E.Ollo.Trains.Models.Person
    >,
        IMeTrain
{
    protected override global::System.Threading.Tasks.Task<global::Trax.Core.Functional.Either<
        global::System.Exception,
        global::Trax.Samples.ContractSchema.E2E.Ollo.Trains.Models.Person
    >> Junctions() => Chain<MeJunction>().Resolve();
}
