using Trax.Samples.ContractSchema.E2E.Ollo.Trains.Items.Item.Junctions;

namespace Trax.Samples.ContractSchema.E2E.Ollo.Trains.Items.Item;

/// <summary>Answers Query.item. An item, or null when the server doesn't know it or the caller may not see it.</summary>
// [TraxAuthorize] admits any signed-in caller. Decide who may call this field: narrow it with Roles
// or Policy, or mark the train [TraxAllowAnonymous] instead if anyone may, as the schema may say.
[global::Trax.Effect.Attributes.TraxAuthorize]
public class ItemTrain
    : global::Trax.Effect.Services.ServiceTrain.ServiceTrain<
        ItemInput,
        global::Trax.Samples.ContractSchema.E2E.Ollo.Trains.Models.Item?
    >,
        IItemTrain
{
    protected override global::System.Threading.Tasks.Task<global::Trax.Core.Functional.Either<
        global::System.Exception,
        global::Trax.Samples.ContractSchema.E2E.Ollo.Trains.Models.Item?
    >> Junctions() => Chain<ItemJunction>().Resolve();
}
