using Trax.Core.Functional;
using Trax.Effect.Attributes;
using Trax.Effect.Services.ServiceTrain;
using Trax.Samples.ContractSchema.Widgets.Tracker.Items.Junctions;

namespace Trax.Samples.ContractSchema.Widgets.Tracker.Items;

/// <summary>Answers <c>Query.item</c> for a signed-in caller: the item, or null when Widgets does not know it.</summary>
[TraxAuthorize]
public sealed class ItemTrain : ServiceTrain<ItemQuery, ItemAnswer?>, IItemTrain
{
    protected override Task<Either<Exception, ItemAnswer?>> Junctions() =>
        Chain<FindItemJunction>().Resolve();
}
